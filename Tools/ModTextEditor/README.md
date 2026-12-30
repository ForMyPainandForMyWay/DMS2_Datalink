# DMS2 文字工坊

一个在本机浏览器里查看、搜索和修改 RimWorld Mod 文字的小工具。点开就能用，不需要安装 Python 包、Node 包或浏览器扩展，也不会把 Mod 内容发送到网络。

![文字工坊界面预览](preview.png)

## 怎么打开

1. 在 Finder 中打开 `Tools/ModTextEditor`。
2. 双击 `start.command`。
3. 终端会显示访问地址（默认是 <http://127.0.0.1:8765/>），浏览器通常会自动打开。

使用期间请保持终端窗口开着；在终端里按 `Ctrl+C` 就会关闭工具。已保存的文字不会因为关闭工具而丢失。

如果系统提示脚本没有执行权限，请在终端执行一次：

```bash
chmod +x "/Users/dongyu/Library/Application Support/Steam/steamapps/common/RimWorld/RimWorld.app/Mods/DMS2_Datalink/Tools/ModTextEditor/start.command"
```

请使用完整的 Mod 路径；直接双击脚本时不需要手动输入路径。

### 其他启动方式

工具只需要系统自带的 Python 3（支持 3.9 及以上）和一个现代浏览器。当前机器使用 macOS 自带的 Python 3.9 和 Microsoft Edge 实测通过。

```bash
cd "Tools/ModTextEditor"
python3 server.py
```

可用参数：

- `--mod-root <路径>`：指定要编辑的 Mod 根目录；默认使用包含本工具的 Mod。
- `--port <端口>`：指定端口；默认从 `8765` 开始寻找可用端口。
- `--no-open`：启动后不自动打开浏览器。
- `--backup-dir <路径>`：指定保存前备份的位置；默认是工具目录下的 `.backups`。

默认端口被本工具占用时，再次启动会直接打开已经在运行的页面；被其他程序占用时，会继续尝试后面的端口，并在终端打印实际地址。

## 能做什么

- **查看与搜索**：左侧列出所有已识别的可见文字，可按名称、正文、词条键、`defName` 或文件名搜索，并按“定义 / 本地化 / 信息”分类。
- **XML 组件说明**：编辑区下方会根据当前条目解释对应的 XML 字段在游戏里的作用，例如 `<label>` 提供显示名称、`<description>` 提供详情说明、`<reportString>` 提供任务进度提示；本地化词条也会说明词条键和当前语言的关系。
- **按语言筛选与对照**：本地化可按简体中文、繁體中文、English 筛选。同一条目的其他语言版本或同一 `ThingDef` / `JobDef` 的其他文字会显示在编辑区下方，点击即可切换。
- **直接保存回 Mod**：修改后点击“保存修改”，或按 `Command+S`（Windows / Linux 为 `Ctrl+S`）。保存后左侧标题和关联文字会立即更新。
- **未保存保护**：有改动的条目会显示橙色标记，顶部会显示未保存数量；切换条目不会立刻丢掉尚未保存的草稿。关闭页面或刷新前若仍有未保存内容，会先提示。
- **格式检查**：会自动转义 `&`、`<`、`>`，不需要手动写成 XML 实体；会保留文本里的字面量 `\n`。若 `{0}`、`{1}` 等占位符发生变化，或把原本有内容的文字清空，会显示警告但仍允许你确认后保存。
- **冲突保护**：保存前会核对文件的 SHA-256 和该条文字的原始内容。如果期间有别的程序改了文件，工具会拒绝覆盖并提示先刷新。
- **自动备份**：每次真正写回文件前，先把原文件完整复制到 `.backups/<时间戳>/<原相对路径>`。备份不会自动删除。

修改保存后，如果 RimWorld 正在运行，需要重新加载存档或重启游戏才能看到新文字。

## 会读取哪些文字

| 位置 | 范围 |
| --- | --- |
| `Defs/**/*.xml`、`Patches/**/*.xml` | 只提取给玩家看的文字字段：`label`、`description`、`labelPlural`、`labelShort`、`labelFemale`、`labelMale`、`labelFemalePlural`、`labelMalePlural`、`descriptionHyperlinks`、`reportString`、`verb`、`gerund`、`jobString`、`letterText`、`letterLabel`、`deathMessage`、`labelNoun`、`labelNounPlural`、`useLabel`、`helpText`、`inspectString`、`customLabel`。 |
| `Languages/**/*.xml` | `LanguageData` 下的所有叶子词条，支持 `Keyed` 和嵌套的 `DefInjected` 文件。 |
| `About/About.xml` | 只包含 Mod 自身的 `<name>` 和 `<description>`，不会列出依赖项的 `displayName`。 |

`defName`、`thingClass`、`texPath`、`packageId`、耗电数值、贴图和 C# 代码等非可见文字字段不会被修改。当前这份 Mod 会被识别为 300 条文字，数字会随着 XML 文件变化自动更新。

## 写入安全

- 服务只监听 `127.0.0.1`，不监听局域网地址；写入请求需要页面里的随机令牌，并检查 `Host` 和 `Origin`。
- 保存时不是把整个 XML 重新序列化，而是定位目标文字节点在文件中的精确字节位置，只替换该节点。因此可以利用 XML 中的注释、BOM、缩进、属性和其他排版保持原样。
- 写回前会先用 XML 解析器验证新文件，并确认重新解析后的目标文字与提交内容一致；验证失败不会写文件。
- 写回使用同目录临时文件加原子替换，并在替换前备份原文件。
- 不支持非 UTF-8 编码的 XML。若某个文字节点内部含有注释、CDATA 或其他内联标记，它会被列出但标为只读，避免误删标记。

## 常见问题

**浏览器提示无法连接，或刷新失败？**  
确认启动工具的终端窗口还开着，并使用终端打印的地址。若页面是在终端已关闭后打开的，保存会失败，重新启动脚本即可。

**改了游戏里没有变化？**  
XML 文字通常在加载时读取。请先保存成功，再重新加载存档或重启 RimWorld；本地化词条还可以检查游戏语言是否对应。

**文件被其他程序改了，保存提示冲突？**  
这是保护行为，工具没有覆盖磁盘上的新内容。先备份或确认外部修改，然后点击右上角“刷新”重新读取；刷新会丢弃页面上尚未保存的草稿，需要先确认。

**想恢复保存前的内容？**  
在 `Tools/ModTextEditor/.backups` 找到对应时间戳的 XML 文件，它就是那次保存前的原文件。把内容复制回目标文件前，请先关闭游戏并确认文件没有被其他编辑器占用。

**这个目录需要打包进 Mod 吗？**  
不需要。`Tools` 是独立的工具目录，不会作为定义、语言或程序集载入游戏。发布 Mod 时可以不打包它。

## 文件与测试

```text
Tools/ModTextEditor/
├── start.command       macOS 双击启动
├── server.py           仅本机 HTTP 服务与静态页面
├── text_store.py       XML 文字提取、校验、备份与精确写回
├── web/                离线前端（HTML / CSS / JavaScript）
├── tests/              后端与接口测试
├── preview.png         界面预览
└── .backups/           每次保存前自动创建，已在 .gitignore 中忽略
```

在工具目录运行测试：

```bash
python3 -B -m unittest discover -s tests -t . -v
```

测试使用临时 Mod 副本，不会改动真实 Mod。当前测试覆盖文字提取、注释与 BOM 保留、空节点和自闭合节点写回、特殊字符转义、过期内容与外部改动冲突、路径越界、令牌和来源检查，以及界面字段说明的完整性。

工具目前只编辑已有的 XML 文字节点，不支持新增或删除条目。若以后要把浏览器页面部署给别人使用，需要重新设计鉴权与文件访问方式，不要直接把当前本机服务暴露到公网。
