"""Read and safely update the visible text inside a RimWorld mod's XML files.

The editor deliberately avoids ``ElementTree.tostring`` for writing: RimWorld
XML files are hand-formatted and may contain comments, a BOM, entities, or
several elements on one line. This module locates the exact byte range of one
text node and replaces only that range, then verifies the result by parsing it
again before anything is written to disk.
"""

from __future__ import annotations

import codecs
import hashlib
import os
import re
import shutil
import tempfile
import threading
import xml.etree.ElementTree as ET
import xml.parsers.expat as expat
from dataclasses import dataclass, field
from datetime import datetime, timezone
from pathlib import Path, PurePosixPath
from typing import Any, Dict, List, Optional, Tuple


TOOL_DIR = Path(__file__).resolve().parent
DEFAULT_BACKUP_DIR = TOOL_DIR / ".backups"

SCOPES = ("Defs", "Languages", "About", "Patches")
AREA_BY_DIR = {
    "Defs": "defs",
    "Languages": "languages",
    "About": "about",
    "Patches": "patches",
}
AREA_ORDER = {"defs": 0, "languages": 1, "about": 2, "patches": 3}
LANGUAGE_ORDER = {"ChineseSimplified": 0, "ChineseTraditional": 1, "English": 2}
LANGUAGE_NAMES = {
    "ChineseSimplified": "简体中文",
    "ChineseTraditional": "繁體中文",
    "English": "English",
}

# RimWorld fields whose element text is shown to players. Technical fields
# such as defName, texPath, paClass, or compClass are intentionally excluded.
DISPLAY_TEXT_TAGS = {
    "label",
    "description",
    "labelPlural",
    "labelShort",
    "labelFemale",
    "labelMale",
    "labelFemalePlural",
    "labelMalePlural",
    "descriptionHyperlinks",
    "reportString",
    "verb",
    "gerund",
    "jobString",
    "letterText",
    "letterLabel",
    "deathMessage",
    "labelNoun",
    "labelNounPlural",
    "useLabel",
    "helpText",
    "inspectString",
    "customLabel",
}

# About.xml has many machine-readable fields and dependency metadata. Only the
# mod's own title and summary are user-facing prose worth editing here.
ABOUT_TEXT_TAGS = {"name", "description"}

CONTROL_CHAR_RE = re.compile(r"[\x00-\x08\x0b\x0c\x0e-\x1f]")
XML_ENCODING_RE = re.compile(
    br"<\?xml[^>]*encoding\s*=\s*[\"']([^\"']+)[\"']", re.IGNORECASE
)
OPEN_TAG_RE = re.compile(br"^(.*?)(\s*)/\s*>$", re.DOTALL)

_WRITE_LOCK = threading.RLock()
MAX_TEXT_BYTES = 1_000_000


class EditorError(Exception):
    """An error that can be shown to the browser as-is."""

    status_code = 400
    code = "bad_request"

    def __init__(self, message: str):
        super().__init__(message)
        self.message = message


class ValidationError(EditorError):
    status_code = 400
    code = "validation_error"


class NotFoundError(EditorError):
    status_code = 404
    code = "not_found"


class ConflictError(EditorError):
    status_code = 409
    code = "conflict"


class XmlFileError(EditorError):
    status_code = 422
    code = "xml_error"


def _sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def _local_tag(name: str) -> str:
    return name.rsplit("}", 1)[-1].rsplit(":", 1)[-1]


def _utc_now() -> str:
    return datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


def escape_xml_text(text: str) -> str:
    """Escape text for use as XML element content (not an attribute)."""

    return text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")


def _find_open_tag_end(data: bytes, start: int) -> int:
    """Return the byte offset just after the opening tag, respecting quotes."""

    i = start + 1
    quote: Optional[int] = None
    while i < len(data):
        ch = data[i]
        if quote is not None:
            if ch == quote:
                quote = None
        elif ch in (34, 39):  # " or '
            quote = ch
        elif ch == 62:  # >
            return i + 1
        i += 1
    raise XmlFileError("XML 开始标签没有闭合。")


@dataclass
class _Frame:
    tag: str
    start: int
    open_end: int
    self_closing: bool
    node_index: int
    parent_index: Optional[int]
    depth: int
    path: str
    children: List[int] = field(default_factory=list)
    child_counts: Dict[str, int] = field(default_factory=dict)
    text_parts: List[str] = field(default_factory=list)
    has_inner_markup: bool = False
    end: Optional[int] = None
    inner_start: Optional[int] = None
    inner_end: Optional[int] = None


@dataclass
class TextNode:
    file: str
    file_hash: str
    area: str
    language: Optional[str]
    tag: str
    field: str
    key: str
    xml_path: str
    node_index: int
    start: int
    open_end: int
    inner_start: int
    inner_end: int
    end: int
    self_closing: bool
    line: int
    column: int
    text: str
    editable: bool
    read_only_reason: Optional[str]
    owner_id: Optional[str]
    owner_type: Optional[str]
    owner_def: Optional[str]
    owner_label: Optional[str]
    ordinal: int = 0

    @property
    def id(self) -> str:
        return self.file + "::" + self.xml_path

    def to_public(self) -> Dict[str, Any]:
        return {
            "id": self.id,
            "file": self.file,
            "fileHash": self.file_hash,
            "area": self.area,
            "language": self.language,
            "languageName": LANGUAGE_NAMES.get(self.language or "", self.language),
            "field": self.field,
            "key": self.key,
            "xmlTag": self.tag,
            "xmlPath": self.xml_path,
            "line": self.line,
            "column": self.column,
            "text": self.text,
            "editable": self.editable,
            "readOnlyReason": self.read_only_reason,
            "ownerId": self.owner_id,
            "ownerType": self.owner_type,
            "ownerDef": self.owner_def,
            "ownerLabel": self.owner_label,
            "ordinal": self.ordinal,
        }


def _check_utf8_encoding(data: bytes) -> None:
    match = XML_ENCODING_RE.search(data[:300])
    if not match:
        return
    declared = match.group(1).decode("ascii", "replace")
    try:
        canonical = codecs.lookup(declared).name
    except LookupError:
        raise XmlFileError("XML 声明了无法识别的编码：%s" % declared)
    if canonical not in ("utf-8", "utf-8-sig"):
        raise XmlFileError("这个工具只支持 UTF-8 编码，当前文件声明为 %s。" % declared)


def parse_xml_document(rel_path: str, data: bytes) -> List[TextNode]:
    """Return editable/visible text nodes found in one XML document."""

    _check_utf8_encoding(data)
    parts = PurePosixPath(rel_path).parts
    if not parts or parts[0] not in AREA_BY_DIR:
        return []
    area = AREA_BY_DIR[parts[0]]
    language: Optional[str] = None
    if area == "languages" and len(parts) >= 3:
        language = parts[1]

    parser = expat.ParserCreate()
    frames: List[_Frame] = []
    stack: List[_Frame] = []

    def start_element(name: str, _attrs: Dict[str, str]) -> None:
        start = parser.CurrentByteIndex
        open_end = _find_open_tag_end(data, start)
        self_closing = data[open_end - 2 : open_end] == b"/>"
        parent = stack[-1] if stack else None
        node_index = len(frames)
        if parent is None:
            path = "/" + name
        else:
            parent.children.append(node_index)
            parent.has_inner_markup = True
            ordinal = parent.child_counts.get(name, 0) + 1
            parent.child_counts[name] = ordinal
            path = parent.path + "/%s[%d]" % (name, ordinal)
        frame = _Frame(
            tag=name,
            start=start,
            open_end=open_end,
            self_closing=self_closing,
            node_index=node_index,
            parent_index=parent.node_index if parent is not None else None,
            depth=len(stack),
            path=path,
        )
        frames.append(frame)
        stack.append(frame)

    def end_element(name: str) -> None:
        if not stack or stack[-1].tag != name:
            raise XmlFileError("XML 标签嵌套异常：%s" % name)
        frame = stack.pop()
        end = parser.CurrentByteIndex
        if frame.self_closing:
            frame.end = end
            frame.inner_start = frame.open_end
            frame.inner_end = frame.open_end
        else:
            if data[end : end + 2] != b"</":
                raise XmlFileError("无法定位文字节点的结束位置。")
            frame.end = end
            frame.inner_start = frame.open_end
            frame.inner_end = end

    def character_data(text: str) -> None:
        if stack:
            stack[-1].text_parts.append(text)

    def mark_markup() -> None:
        if stack:
            stack[-1].has_inner_markup = True

    parser.StartElementHandler = start_element
    parser.EndElementHandler = end_element
    parser.CharacterDataHandler = character_data
    parser.CommentHandler = lambda _text: mark_markup()
    parser.ProcessingInstructionHandler = lambda _target, _data: mark_markup()
    parser.StartCdataSectionHandler = mark_markup
    try:
        parser.Parse(data, True)
    except expat.ExpatError as exc:
        raise XmlFileError(
            "XML 解析失败：第 %s 行第 %s 列，%s"
            % (exc.lineno, exc.offset + 1, expat.ErrorString(exc.code))
        )

    if not frames:
        return []

    by_index = {frame.node_index: frame for frame in frames}
    root_index = frames[0].node_index
    file_hash = _sha256(data)

    def child_text(owner: _Frame, wanted_local: str) -> Optional[str]:
        for child_index in owner.children:
            child = by_index[child_index]
            if _local_tag(child.tag) != wanted_local or child.children:
                continue
            if child.has_inner_markup:
                continue
            return "".join(child.text_parts).strip()
        return None

    owner_cache: Dict[int, Tuple[Optional[str], Optional[str]]] = {}

    def owner_metadata(owner_index: int) -> Tuple[Optional[str], Optional[str]]:
        if owner_index not in owner_cache:
            owner = by_index[owner_index]
            owner_cache[owner_index] = (
                child_text(owner, "defName"),
                child_text(owner, "label"),
            )
        return owner_cache[owner_index]

    nodes: List[TextNode] = []
    for frame in frames:
        if frame.children:
            continue
        local = _local_tag(frame.tag)

        if area in ("defs", "patches"):
            if frame.depth < 2 or local not in DISPLAY_TEXT_TAGS:
                continue
        elif area == "about":
            if frame.parent_index != root_index or local not in ABOUT_TEXT_TAGS:
                continue
        # Every leaf below LanguageData is a localization entry. This supports
        # both Keyed and nested DefInjected language files.

        raw_inner = data[frame.inner_start : frame.inner_end]  # type: ignore[index]
        editable = not frame.has_inner_markup and b"<" not in raw_inner
        reason = None if editable else "此文字节点内包含注释、CDATA 或其他内联标记，暂不支持直接编辑。"
        text = "".join(frame.text_parts)
        last_newline = data.rfind(b"\n", 0, frame.start)
        line = data.count(b"\n", 0, frame.start) + 1
        column = frame.start - last_newline

        ancestor_tags: List[str] = []
        walk: Optional[_Frame] = frame
        while walk is not None:
            ancestor_tags.append(walk.tag)
            walk = by_index[walk.parent_index] if walk.parent_index is not None else None
        ancestor_tags.reverse()

        key = ".".join(ancestor_tags[1:]) if area == "languages" else local
        owner_id = None
        owner_type = None
        owner_def = None
        owner_label = None
        if area in ("defs", "patches"):
            direct_child = frame
            while direct_child.parent_index is not None:
                parent = by_index[direct_child.parent_index]
                if parent.node_index == root_index:
                    break
                direct_child = parent
            if direct_child.node_index != frame.node_index:
                owner_id = rel_path + "::" + direct_child.path
                owner_type = _local_tag(direct_child.tag)
                owner_def, owner_label = owner_metadata(direct_child.node_index)
            elif frame.depth == 1:
                owner_id = rel_path + "::" + frame.path
                owner_type = _local_tag(frame.tag)

        nodes.append(
            TextNode(
                file=rel_path,
                file_hash=file_hash,
                area=area,
                language=language,
                tag=frame.tag,
                field=local,
                key=key,
                xml_path=frame.path,
                node_index=frame.node_index,
                start=frame.start,
                open_end=frame.open_end,
                inner_start=frame.inner_start,  # type: ignore[arg-type]
                inner_end=frame.inner_end,  # type: ignore[arg-type]
                end=frame.end,  # type: ignore[arg-type]
                self_closing=frame.self_closing,
                line=line,
                column=column,
                text=text,
                editable=editable,
                read_only_reason=reason,
                owner_id=owner_id,
                owner_type=owner_type,
                owner_def=owner_def,
                owner_label=owner_label,
            )
        )

    return nodes


def _iter_xml_files(root: Path) -> List[Tuple[str, Path]]:
    found: List[Tuple[str, Path]] = []
    for scope in SCOPES:
        base = root / scope
        if not base.is_dir():
            continue
        for path in sorted(base.rglob("*.xml")):
            if not path.is_file() or path.name.startswith("."):
                continue
            if path.is_symlink():
                continue
            found.append((path.relative_to(root).as_posix(), path))
    return found


def _sort_key(node: TextNode) -> Tuple[int, int, str, int, int]:
    language_rank = (
        LANGUAGE_ORDER.get(node.language or "", 99) if node.area == "languages" else -1
    )
    return (
        AREA_ORDER.get(node.area, 99),
        language_rank,
        node.file,
        node.line,
        node.column,
    )


def _read_mod_info(root: Path) -> Dict[str, str]:
    info = {"name": root.name, "packageId": "", "author": ""}
    about = root / "About" / "About.xml"
    if not about.is_file():
        return info
    try:
        tree = ET.parse(str(about))
        document = tree.getroot()
        for key, tag in (("name", "name"), ("packageId", "packageId"), ("author", "author")):
            element = document.find(tag)
            if element is not None and element.text:
                info[key] = element.text.strip()
    except (ET.ParseError, OSError):
        pass
    return info


def load_workspace(root: Path) -> Dict[str, Any]:
    """Load all visible text entries and per-file revisions."""

    root = Path(root).resolve()
    all_nodes: List[TextNode] = []
    files: List[Dict[str, Any]] = []
    errors: List[Dict[str, str]] = []

    for rel_path, path in _iter_xml_files(root):
        try:
            data = path.read_bytes()
            nodes = parse_xml_document(rel_path, data)
        except (OSError, XmlFileError) as exc:
            errors.append({"file": rel_path, "message": str(exc)})
            continue
        if not nodes:
            continue
        all_nodes.extend(nodes)
        files.append(
            {
                "path": rel_path,
                "hash": nodes[0].file_hash,
                "entryCount": len(nodes),
                "area": nodes[0].area,
            }
        )

    all_nodes.sort(key=_sort_key)
    for ordinal, node in enumerate(all_nodes):
        node.ordinal = ordinal
    files.sort(
        key=lambda item: (
            AREA_ORDER.get(item["area"], 99),
            LANGUAGE_ORDER.get(PurePosixPath(item["path"]).parts[1], 99)
            if len(PurePosixPath(item["path"]).parts) >= 3
            else 99,
            item["path"],
        )
    )

    counts: Dict[str, int] = {"all": len(all_nodes)}
    for entry in all_nodes:
        counts[entry.area] = counts.get(entry.area, 0) + 1

    return {
        "mod": _read_mod_info(root),
        "generatedAt": _utc_now(),
        "entries": [node.to_public() for node in all_nodes],
        "files": files,
        "errors": errors,
        "counts": counts,
    }


def _resolve_target(root: Path, rel_path: str) -> Path:
    pure = PurePosixPath(rel_path)
    if pure.is_absolute() or ".." in pure.parts or not pure.parts:
        raise NotFoundError("文件路径无效。")
    if pure.parts[0] not in SCOPES or pure.suffix.lower() != ".xml":
        raise NotFoundError("只能修改 Mod 的文字 XML 文件。")
    root_resolved = root.resolve()
    target = (root_resolved / Path(*pure.parts)).resolve()
    try:
        target.relative_to(root_resolved)
    except ValueError:
        raise NotFoundError("文件路径超出了 Mod 目录。")
    if not target.is_file() or target.is_symlink():
        raise NotFoundError("找不到要修改的文件。")
    return target


def _make_backup(root: Path, rel_path: str, target: Path, backup_base: Path) -> Path:
    stamp = datetime.now().strftime("%Y%m%d-%H%M%S-%f")
    backup_dir = backup_base.resolve() / stamp
    backup_dir.mkdir(parents=True, exist_ok=False)
    destination = backup_dir / Path(*PurePosixPath(rel_path).parts)
    destination.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(str(target), str(destination))
    return destination


def _atomic_write(target: Path, data: bytes) -> None:
    stat = target.stat()
    descriptor, temporary_name = tempfile.mkstemp(
        prefix=".modtext-", suffix=".tmp", dir=str(target.parent)
    )
    try:
        with os.fdopen(descriptor, "wb") as handle:
            handle.write(data)
            handle.flush()
            os.fsync(handle.fileno())
        os.chmod(temporary_name, stat.st_mode & 0o7777)
        os.replace(temporary_name, str(target))
    except Exception:
        try:
            os.unlink(temporary_name)
        except OSError:
            pass
        raise


def save_entry(
    root: Path,
    file: str,
    entry_id: str,
    new_text: str,
    expected_file_hash: str,
    expected_text: str,
    backup_root: Optional[Path] = None,
) -> Dict[str, Any]:
    """Save one text node, refusing to overwrite stale or changed content."""

    with _WRITE_LOCK:
        root = Path(root).resolve()
        if not isinstance(file, str) or not isinstance(entry_id, str) or not isinstance(new_text, str):
            raise ValidationError("保存请求的字段类型不正确。")
        if not isinstance(expected_file_hash, str) or not isinstance(expected_text, str):
            raise ValidationError("缺少用于检查文件冲突的信息，请刷新后重试。")
        target = _resolve_target(root, file)
        if CONTROL_CHAR_RE.search(new_text):
            raise ValidationError("文字中包含 XML 不允许的控制字符，无法保存。")
        normalized = new_text.replace("\r\n", "\n").replace("\r", "\n")
        try:
            encoded_text = normalized.encode("utf-8")
        except UnicodeEncodeError:
            raise ValidationError("文字中包含无法编码的字符，无法保存。")
        if len(encoded_text) > MAX_TEXT_BYTES:
            raise ValidationError("这段文字太长了，超过了单条 1 MB 的保存上限。")

        try:
            raw = target.read_bytes()
        except OSError as exc:
            raise EditorError("读取文件失败：%s" % exc)
        if _sha256(raw) != expected_file_hash.lower():
            raise ConflictError("文件已被其他程序修改，本次没有保存。请先刷新页面并确认最新内容。")

        try:
            nodes = parse_xml_document(file, raw)
        except XmlFileError as exc:
            raise ConflictError("文件当前无法解析，本次没有保存：%s" % exc.message)
        node = next((item for item in nodes if item.id == entry_id), None)
        if node is None:
            raise ConflictError("找不到要修改的文字条目，文件可能已经变化，请刷新页面。")
        if node.text != expected_text:
            raise ConflictError("这段文字已在外部被修改，本次没有保存。请先刷新页面并确认最新内容。")
        if not node.editable:
            raise ValidationError(node.read_only_reason or "这段文字暂时不能编辑。")

        escaped = escape_xml_text(normalized).encode("utf-8")
        if node.self_closing:
            opening = raw[node.start : node.open_end]
            match = OPEN_TAG_RE.match(opening)
            if not match:
                raise ValidationError("无法安全改写这个空文字节点。")
            replacement = (
                match.group(1)
                + b">"
                + escaped
                + b"</"
                + node.tag.encode("utf-8")
                + b">"
            )
            candidate = raw[: node.start] + replacement + raw[node.end :]
        else:
            candidate = raw[: node.inner_start] + escaped + raw[node.inner_end :]

        try:
            ET.fromstring(candidate)
        except ET.ParseError as exc:
            raise ValidationError("保存后的 XML 无法解析，修改未写入：%s" % exc)

        try:
            verified_nodes = parse_xml_document(file, candidate)
        except XmlFileError as exc:
            raise ValidationError("保存后的 XML 未通过检查，修改未写入：%s" % exc.message)
        verified = next((item for item in verified_nodes if item.id == entry_id), None)
        if verified is None or verified.text != normalized:
            raise ValidationError("保存后的文字校验失败，修改未写入。")

        changed = candidate != raw
        backup_created = False
        saved_at = _utc_now()
        if changed:
            backup_base = (backup_root or DEFAULT_BACKUP_DIR).resolve()
            try:
                _make_backup(root, file, target, backup_base)
                _atomic_write(target, candidate)
            except OSError as exc:
                raise EditorError("写入文件失败，修改未保存：%s" % exc)
            backup_created = True
            file_hash = _sha256(candidate)
        else:
            file_hash = _sha256(raw)

        for item in verified_nodes:
            item.file_hash = file_hash
        try:
            verified_saved = next(item for item in verified_nodes if item.id == entry_id)
        except StopIteration:
            raise EditorError("保存后的文字条目丢失，请刷新页面检查文件。")

        return {
            "entry": verified_saved.to_public(),
            "file": {"path": file, "hash": file_hash},
            "fileEntries": [item.to_public() for item in verified_nodes],
            "backupCreated": backup_created,
            "changed": changed,
            "savedAt": saved_at,
        }
