(function () {
    "use strict";

    var TOKEN = (document.querySelector('meta[name="editor-token"]') || {}).content || "";
    var MAX_TEXTAREA_HEIGHT = 460;
    var MIN_TEXTAREA_HEIGHT = 194;
    var CONTROL_CHAR_RE = /[\u0000-\u0008\u000B\u000C\u000E-\u001F]/;
    var PLACEHOLDER_RE = /\{[0-9]+\}/g;

    var AREA_LABELS = {
        defs: "定义文字",
        languages: "本地化词条",
        about: "Mod 信息",
        patches: "补丁文字"
    };
    var ABOUT_FIELD_LABELS = { name: "Mod 名称", description: "Mod 简介" };
    var FIELD_LABELS = {
        label: "名称",
        description: "描述",
        reportString: "进度提示",
        verb: "动词",
        gerund: "进行时",
        useLabel: "使用提示",
        helpText: "帮助文字",
        inspectString: "检查信息",
        labelPlural: "复数名称",
        labelShort: "短名称",
        jobString: "工作文字",
        letterText: "信件正文",
        letterLabel: "信件标题",
        deathMessage: "死亡提示",
        labelNoun: "名词名称",
        labelNounPlural: "名词复数",
        customLabel: "自定义名称"
    };
    var XML_FIELD_HELP = {
        label: {
            role: "显示名称",
            text: "为这个定义提供游戏内看到的名称，例如物品、建筑、研究、状态或工作指令的标题。"
        },
        description: {
            role: "详情说明",
            text: "显示在物品、建筑、研究等详情面板中的介绍文字，用于说明用途、效果和使用条件。文本里的 \\n 会作为换行符。"
        },
        labelPlural: {
            role: "复数名称",
            text: "在英文等需要区分单复数的语境里使用的复数名称；中文通常不依赖单复数形式。"
        },
        labelShort: {
            role: "短名称",
            text: "界面空间较小时使用的简短名称，例如紧凑列表、标签或地图标记。"
        },
        labelFemale: {
            role: "女性名称",
            text: "在需要按角色性别选择名称时使用的女性形式。"
        },
        labelMale: {
            role: "男性名称",
            text: "在需要按角色性别选择名称时使用的男性形式。"
        },
        labelFemalePlural: {
            role: "女性复数名称",
            text: "在需要同时区分性别和单复数时使用的女性复数形式。"
        },
        labelMalePlural: {
            role: "男性复数名称",
            text: "在需要同时区分性别和单复数时使用的男性复数形式。"
        },
        descriptionHyperlinks: {
            role: "关联链接",
            text: "附加在说明文字后的可点击引用，通常用于跳转到相关的研究、物品或帮助条目。"
        },
        reportString: {
            role: "进度提示",
            text: "角色执行任务时显示在工作进度或状态里的描述句，例如「正在启动TargetA。」其中的 TargetA、TargetB 会被游戏替换成实际目标名称，修改时请保留这些标记。"
        },
        verb: {
            role: "动作动词",
            text: "工作指令或按钮上显示的动作名称，例如「启动」「改装」。通常与 gerund（进行时形式）成对出现。"
        },
        gerund: {
            role: "进行时形式",
            text: "角色进行该工作时的「正在…」表达，例如「正在改装」。通常与 verb（动作动词）成对出现。"
        },
        jobString: {
            role: "任务文字",
            text: "任务或工作的说明标签，用于在游戏提示、任务列表或调试信息中标识这项工作；具体显示位置由它所在的定义决定。"
        },
        letterText: {
            role: "信件正文",
            text: "事件、任务或袭击等弹出的信件窗口里的正文，通常支持较长文本和换行。"
        },
        letterLabel: {
            role: "信件标题",
            text: "信件弹窗或通知的标题，用来概括这封信件或事件。"
        },
        deathMessage: {
            role: "死亡提示",
            text: "单位死亡时用于生成通知或日志信息的文字。"
        },
        labelNoun: {
            role: "名词名称",
            text: "在自动拼接语句中当作名词使用的名称形式，例如数量或状态句里的对象名称。"
        },
        labelNounPlural: {
            role: "名词复数",
            text: "自动拼接语句需要复数名词时使用的名称形式。"
        },
        useLabel: {
            role: "使用提示",
            text: "物品或能力被使用时的操作名称，例如「使用轨道卫星劫持器」，通常出现在右键菜单或使用按钮上。"
        },
        helpText: {
            role: "帮助说明",
            text: "命令、按钮或操作的帮助文字，通常在鼠标悬停提示或帮助面板中显示。"
        },
        inspectString: {
            role: "检查信息",
            text: "选中物体时附加在检查面板中的说明行，用于展示额外的状态或效果信息。"
        },
        customLabel: {
            role: "自定义名称",
            text: "覆盖默认显示名称的自定义标签，用于需要单独命名的条目。"
        }
    };
    var ABOUT_FIELD_HELP = {
        name: {
            role: "Mod 名称",
            text: "显示在 RimWorld 的 Mod 列表、依赖项和加载顺序等管理界面中的名称。"
        },
        description: {
            role: "Mod 简介",
            text: "显示在 Mod 详情中的介绍文字，可用来概括这个 Mod 的内容、玩法和前置要求。"
        }
    };
    var FALLBACK_XML_HELP = {
        role: "自定义文字组件",
        text: "这是 RimWorld 的可见文字字段，会显示在它所属定义对应的游戏界面中。"
    };
    var LANGUAGE_TONES = {
        ChineseSimplified: "zh-hans",
        ChineseTraditional: "zh-hant",
        English: "en"
    };
    var LANGUAGE_ORDER = {
        ChineseSimplified: 0,
        ChineseTraditional: 1,
        English: 2
    };
    var LANGUAGE_NAMES = {
        ChineseSimplified: "简体中文",
        ChineseTraditional: "繁體中文",
        English: "English"
    };

    var isMac = /Mac|iPhone|iPad/.test(navigator.platform || "");

    var state = {
        loaded: false,
        entries: [],
        entryMap: new Map(),
        files: [],
        errors: [],
        mod: {},
        selectedId: null,
        filter: "all",
        language: "all",
        query: "",
        savingId: null,
        refreshLoading: false
    };

    function byId(id) {
        return document.getElementById(id);
    }

    var refs = {
        brandSubtitle: byId("brandSubtitle"),
        statEntries: byId("statEntries"),
        statFiles: byId("statFiles"),
        statUnsaved: byId("statUnsaved"),
        unsavedStat: byId("unsavedStat"),
        statSeparatorUnsaved: byId("statSeparatorUnsaved"),
        refreshButton: byId("refreshButton"),
        refreshLabel: byId("refreshLabel"),
        parseWarnings: byId("parseWarnings"),
        searchInput: byId("searchInput"),
        languageFilters: byId("languageFilters"),
        resultSummary: byId("resultSummary"),
        entryList: byId("entryList"),
        loadingState: byId("loadingState"),
        fatalState: byId("fatalState"),
        fatalMessage: byId("fatalMessage"),
        retryButton: byId("retryButton"),
        emptyEditor: byId("emptyEditor"),
        editorShell: byId("editorShell"),
        editorView: byId("editorView"),
        crumbArea: byId("crumbArea"),
        crumbFile: byId("crumbFile"),
        crumbLine: byId("crumbLine"),
        entryStatus: byId("entryStatus"),
        entryTitle: byId("entryTitle"),
        entryKind: byId("entryKind"),
        entrySubtitle: byId("entrySubtitle"),
        metaPills: byId("metaPills"),
        fieldName: byId("fieldName"),
        charCount: byId("charCount"),
        textInput: byId("textInput"),
        validationMessage: byId("validationMessage"),
        xmlHelpTag: byId("xmlHelpTag"),
        xmlHelpRole: byId("xmlHelpRole"),
        xmlHelpText: byId("xmlHelpText"),
        xmlHelpContext: byId("xmlHelpContext"),
        resetButton: byId("resetButton"),
        saveButton: byId("saveButton"),
        saveButtonLabel: byId("saveButtonLabel"),
        shortcutHint: byId("shortcutHint"),
        relatedSection: byId("relatedSection"),
        relatedTitle: byId("relatedTitle"),
        relatedHint: byId("relatedHint"),
        relatedList: byId("relatedList"),
        countAll: byId("countAll"),
        countDefs: byId("countDefs"),
        countLanguages: byId("countLanguages"),
        countAbout: byId("countAbout"),
        countPatches: byId("countPatches"),
        patchFilter: byId("patchFilter"),
        toast: byId("toast"),
        confirmDialog: byId("confirmDialog"),
        confirmTitle: byId("confirmTitle"),
        confirmMessage: byId("confirmMessage"),
        confirmCancel: byId("confirmCancel"),
        confirmOk: byId("confirmOk")
    };

    var filterButtons = Array.prototype.slice.call(document.querySelectorAll("[data-filter]"));
    var languageButtons = Array.prototype.slice.call(document.querySelectorAll("[data-language]"));
    var toastTimer = null;
    var pendingConfirmResolve = null;

    function makeEl(tag, className, text) {
        var node = document.createElement(tag);
        if (className) {
            node.className = className;
        }
        if (text !== undefined && text !== null) {
            node.textContent = String(text);
        }
        return node;
    }

    function currentEntry() {
        return state.selectedId ? state.entryMap.get(state.selectedId) || null : null;
    }

    function dirtyEntries() {
        return state.entries.filter(function (entry) {
            return entry.draft !== entry.baseline;
        });
    }

    function uniqueSorted(list) {
        return Array.from(new Set(list));
    }

    function placeholders(text) {
        return (String(text).match(PLACEHOLDER_RE) || []).slice().sort();
    }

    function placeholderSummary(tokens) {
        var unique = uniqueSorted(tokens);
        return unique.length ? unique.join("、") : "无";
    }

    function validateText(entry) {
        var result = { errors: [], warnings: [], info: "" };
        if (CONTROL_CHAR_RE.test(entry.draft)) {
            result.errors.push("文字中包含 XML 不允许的控制字符，无法保存。请删除这些字符后重试。");
        }
        var before = placeholders(entry.baseline);
        var after = placeholders(entry.draft);
        if (before.join("|") !== after.join("|")) {
            result.warnings.push(
                "占位符发生了变化：原为 " + placeholderSummary(before) +
                "，现在为 " + placeholderSummary(after) +
                "。请确认游戏内替换后仍能正确显示。"
            );
        }
        if (entry.baseline.trim() !== "" && entry.draft.trim() === "") {
            result.warnings.push("这段文字现在为空，保存后游戏内将不显示任何内容。");
        }
        if (!result.errors.length && !result.warnings.length && before.length) {
            result.info = "占位符 " + placeholderSummary(before) + " 保持不变。";
        }
        return result;
    }

    function isNameField(field) {
        return field === "label" || field === "name" || field === "labelPlural" ||
            field === "labelShort" || field === "customLabel";
    }

    function getDirectOwnerLabelEntry(entry) {
        if (!entry.ownerId) {
            return null;
        }
        return state.entryMap.get(entry.ownerId + "/label[1]") || null;
    }

    function getEntryTitle(entry) {
        if (entry.area === "languages") {
            return entry.key;
        }
        if (entry.area === "about") {
            return ABOUT_FIELD_LABELS[entry.field] || entry.field;
        }
        if (isNameField(entry.field)) {
            return entry.draft.trim() || entry.ownerDef || "未命名条目";
        }
        var labelEntry = getDirectOwnerLabelEntry(entry);
        var label = labelEntry ? labelEntry.draft.trim() : String(entry.ownerLabel || "").trim();
        return label || entry.ownerDef || entry.field;
    }

    function getBadge(entry) {
        if (entry.area === "languages") {
            return {
                text: entry.languageName || entry.language || "本地化",
                tone: LANGUAGE_TONES[entry.language] || "name"
            };
        }
        if (entry.area === "about") {
            return { text: "Mod 信息", tone: "about" };
        }
        if (isNameField(entry.field)) {
            return { text: FIELD_LABELS[entry.field] || "名称", tone: "name" };
        }
        if (entry.field === "description") {
            return { text: "描述", tone: "desc" };
        }
        if (entry.field === "reportString" || entry.field === "useLabel" ||
            entry.field === "helpText" || entry.field === "inspectString") {
            return { text: FIELD_LABELS[entry.field] || "提示", tone: "hint" };
        }
        if (entry.field === "verb" || entry.field === "gerund" || entry.field === "jobString") {
            return { text: FIELD_LABELS[entry.field] || "动作", tone: "hint" };
        }
        return { text: FIELD_LABELS[entry.field] || entry.field, tone: "desc" };
    }

    function singleLinePreview(text) {
        return String(text).replace(/[ \t\r\n]+/g, " ").trim();
    }

    function getEntrySnippet(entry) {
        if ((entry.area === "defs" || entry.area === "patches") && isNameField(entry.field) && entry.ownerDef) {
            return "defName · " + entry.ownerDef;
        }
        return singleLinePreview(entry.draft) || "（空）";
    }

    function setHashForEntry(id) {
        try {
            window.history.replaceState(null, "", "#entry=" + encodeURIComponent(id));
        } catch (_error) {
            // Hash navigation is a convenience; the editor still works without it.
        }
    }

    function readHashEntryId() {
        var hash = window.location.hash.replace(/^#/, "");
        if (hash.indexOf("entry=") !== 0) {
            return null;
        }
        try {
            return decodeURIComponent(hash.slice("entry=".length));
        } catch (_error) {
            return null;
        }
    }

    function showToast(message, tone) {
        window.clearTimeout(toastTimer);
        refs.toast.textContent = message;
        refs.toast.dataset.tone = tone || "success";
        refs.toast.classList.add("is-visible");
        toastTimer = window.setTimeout(function () {
            refs.toast.classList.remove("is-visible");
        }, tone === "error" ? 5600 : 3600);
    }

    function updateUnsavedStat() {
        var count = dirtyEntries().length;
        refs.statUnsaved.textContent = String(count);
        refs.unsavedStat.hidden = count === 0;
        refs.statSeparatorUnsaved.hidden = count === 0;
    }

    function updateFilterControls() {
        filterButtons.forEach(function (button) {
            var active = button.dataset.filter === state.filter;
            button.classList.toggle("is-active", active);
            button.setAttribute("aria-pressed", active ? "true" : "false");
        });
        languageButtons.forEach(function (button) {
            var active = button.dataset.language === state.language;
            button.classList.toggle("is-active", active);
            button.setAttribute("aria-pressed", active ? "true" : "false");
        });
        refs.languageFilters.hidden = state.filter !== "languages";
    }

    function updateFilterCounts() {
        var counts = { all: state.entries.length, defs: 0, languages: 0, about: 0, patches: 0 };
        state.entries.forEach(function (entry) {
            counts[entry.area] = (counts[entry.area] || 0) + 1;
        });
        refs.countAll.textContent = String(counts.all);
        refs.countDefs.textContent = String(counts.defs);
        refs.countLanguages.textContent = String(counts.languages);
        refs.countAbout.textContent = String(counts.about);
        refs.countPatches.textContent = String(counts.patches);
        refs.patchFilter.hidden = counts.patches === 0;
        if (state.filter === "patches" && counts.patches === 0) {
            state.filter = "all";
        }
        updateFilterControls();
    }

    function entryHaystack(entry) {
        return [
            getEntryTitle(entry),
            entry.draft,
            entry.baseline,
            entry.key,
            entry.field,
            entry.ownerDef,
            entry.ownerLabel,
            entry.ownerType,
            entry.file,
            entry.languageName,
            entry.xmlTag
        ].filter(Boolean).join(" ").toLocaleLowerCase();
    }

    function getVisibleEntries() {
        var terms = state.query.toLocaleLowerCase().trim().split(/\s+/).filter(Boolean);
        return state.entries.filter(function (entry) {
            if (state.filter !== "all" && entry.area !== state.filter) {
                return false;
            }
            if (state.filter === "languages" && state.language !== "all" &&
                entry.language !== state.language) {
                return false;
            }
            if (!terms.length) {
                return true;
            }
            var haystack = entryHaystack(entry);
            return terms.every(function (term) {
                return haystack.indexOf(term) !== -1;
            });
        });
    }

    function makeKindBadge(entry, editor) {
        var badgeInfo = getBadge(entry);
        var badge = makeEl("span", "kind-badge" + (editor ? " is-editor" : ""), badgeInfo.text);
        badge.dataset.tone = badgeInfo.tone;
        return badge;
    }

    function updateResultSummary(count) {
        var summary = "";
        if (state.query.trim()) {
            summary = "找到 " + count + " 条匹配";
        } else if (state.filter === "all") {
            summary = "共 " + state.entries.length + " 条文字";
        } else if (state.filter === "languages" && state.language !== "all") {
            summary = (LANGUAGE_NAMES[state.language] || state.language) + " · " + count + " 条";
        } else {
            summary = (AREA_LABELS[state.filter] || "文字") + " · " + count + " 条";
        }
        refs.resultSummary.textContent = summary;
    }

    function makeEmptyList() {
        var box = makeEl("div", "list-empty");
        box.appendChild(makeEl("strong", "", state.entries.length ? "没有找到匹配的文字" : "这个 Mod 里还没有可显示的文字"));
        box.appendChild(makeEl(
            "span",
            "",
            state.entries.length
                ? "可以换一个关键词，或切换到“全部”类别再找找。"
                : "请确认 Defs、Languages 或 About.xml 中有可显示的文字。"
        ));
        return box;
    }

    function renderList(preserveScroll) {
        var previousScroll = refs.entryList.scrollTop;
        var visible = getVisibleEntries();
        refs.entryList.replaceChildren();
        if (!visible.length) {
            refs.entryList.appendChild(makeEmptyList());
        } else {
            var fragment = document.createDocumentFragment();
            visible.forEach(function (entry) {
                var active = entry.id === state.selectedId;
                var dirty = entry.draft !== entry.baseline;
                var button = makeEl("button", "entry-item" + (active ? " is-active" : "") + (dirty ? " is-dirty" : ""));
                button.type = "button";
                button.dataset.entryId = entry.id;
                button.dataset.area = entry.area;
                if (active) {
                    button.setAttribute("aria-current", "true");
                }

                var body = makeEl("span", "entry-body");
                var top = makeEl("span", "entry-top");
                var title = getEntryTitle(entry);
                var titleNode = makeEl("span", "entry-title", title);
                titleNode.title = title;
                top.appendChild(titleNode);
                top.appendChild(makeKindBadge(entry, false));

                var snippetText = getEntrySnippet(entry);
                var snippet = makeEl("span", "entry-snippet" + (snippetText === "（空）" ? " is-empty" : ""), snippetText);
                var footer = makeEl("span", "entry-footer");
                var fileNode = makeEl("span", "entry-file", entry.file);
                fileNode.title = entry.file;
                footer.appendChild(fileNode);
                footer.appendChild(makeEl("span", "entry-line", "L" + entry.line));

                body.appendChild(top);
                body.appendChild(snippet);
                body.appendChild(footer);
                button.appendChild(body);
                button.appendChild(makeEl("span", "dirty-dot"));
                fragment.appendChild(button);
            });
            refs.entryList.appendChild(fragment);
        }
        updateResultSummary(visible.length);
        updateUnsavedStat();
        if (preserveScroll) {
            refs.entryList.scrollTop = previousScroll;
        } else {
            refs.entryList.scrollTop = 0;
        }
    }

    function autoGrow() {
        var textarea = refs.textInput;
        textarea.style.height = "auto";
        var needed = textarea.scrollHeight + 2;
        var nextHeight = Math.max(MIN_TEXTAREA_HEIGHT, Math.min(needed, MAX_TEXTAREA_HEIGHT));
        textarea.style.height = nextHeight + "px";
        textarea.style.overflowY = needed > MAX_TEXTAREA_HEIGHT ? "auto" : "hidden";
    }

    function addMetaPill(label, value) {
        var pill = makeEl("span", "meta-pill");
        pill.appendChild(makeEl("span", "meta-label", label));
        var code = makeEl("code", "", value);
        code.title = value;
        pill.appendChild(code);
        refs.metaPills.appendChild(pill);
    }

    function renderMeta(entry) {
        refs.metaPills.replaceChildren();
        if (entry.area === "languages") {
            addMetaPill("语言", entry.languageName || entry.language || "未知");
            addMetaPill("词条键", entry.key);
            addMetaPill("XML 标签", "<" + entry.xmlTag + ">");
        } else if (entry.area === "about") {
            addMetaPill("文件", "About/About.xml");
            addMetaPill("XML 字段", "<" + entry.xmlTag + ">");
        } else {
            if (entry.ownerType) {
                addMetaPill("定义类型", entry.ownerType);
            }
            if (entry.ownerDef) {
                addMetaPill("defName", entry.ownerDef);
            }
            addMetaPill("XML 字段", "<" + entry.xmlTag + ">");
        }
    }

    function getXmlComponentHelp(entry) {
        var tag = "<" + entry.xmlTag + ">";
        if (entry.area === "languages") {
            var fullKey = entry.key && entry.key !== entry.xmlTag ? "完整词条键为 " + entry.key + "。" : "";
            return {
                tag: tag,
                role: "本地化词条键",
                text: "这是一个本地化词条，不属于固定的物品字段。游戏代码或界面会按词条键读取当前语言的文字；切换游戏语言时，RimWorld 会从对应语言文件里读取同一个键。",
                context: "当前显示的是" + (entry.languageName || entry.language || "该语言") +
                    "版本。" + fullKey + "它的实际显示位置由引用这个键的代码或界面决定；同词条的其他语言可在下方对照。"
            };
        }
        if (entry.area === "about") {
            var aboutHelp = ABOUT_FIELD_HELP[entry.field] || FALLBACK_XML_HELP;
            return {
                tag: tag,
                role: aboutHelp.role,
                text: aboutHelp.text,
                context: "位于 About/About.xml，只影响 Mod 管理界面的展示信息，不会改变物品或玩法数值。"
            };
        }
        var fieldHelp = XML_FIELD_HELP[entry.field] || FALLBACK_XML_HELP;
        var owner = entry.ownerType
            ? "当前字段位于 " + entry.ownerType + (entry.ownerDef ? " · " + entry.ownerDef : "") + " 中。"
            : "";
        var patchNote = entry.area === "patches" ? "这是通过补丁加入游戏定义的文字。" : "";
        return {
            tag: tag,
            role: fieldHelp.role,
            text: fieldHelp.text,
            context: owner + patchNote
        };
    }

    function renderXmlHelp(entry) {
        var help = getXmlComponentHelp(entry);
        refs.xmlHelpTag.textContent = help.tag;
        refs.xmlHelpTag.title = help.tag;
        refs.xmlHelpRole.textContent = help.role;
        refs.xmlHelpText.textContent = help.text;
        refs.xmlHelpContext.textContent = help.context;
        refs.xmlHelpContext.hidden = !help.context;
    }

    function renderValidation(entry) {
        var box = refs.validationMessage;
        var tone = "";
        var message = "";
        if (entry.saveError) {
            tone = "is-error";
            message = entry.saveError;
        } else {
            var validation = validateText(entry);
            if (validation.errors.length) {
                tone = "is-error";
                message = validation.errors.join(" ");
            } else if (validation.warnings.length) {
                tone = "is-warning";
                message = validation.warnings.join(" ");
            } else if (validation.info) {
                tone = "is-info";
                message = validation.info;
            }
        }
        box.className = "validation" + (tone ? " " + tone : "");
        box.textContent = message;
        box.hidden = !message;
    }

    function renderRelated(entry) {
        var related = [];
        var title = "";
        var hint = "";
        if (entry.area === "languages") {
            related = state.entries.filter(function (item) {
                return item.area === "languages" && item.key === entry.key && item.id !== entry.id;
            });
            related.sort(function (a, b) {
                var orderA = LANGUAGE_ORDER[a.language];
                var orderB = LANGUAGE_ORDER[b.language];
                return (orderA === undefined ? 99 : orderA) - (orderB === undefined ? 99 : orderB);
            });
            title = "其他语言版本";
            hint = "同一词条键的不同语言，点击即可切换对照。";
        } else if ((entry.area === "defs" || entry.area === "patches") && entry.ownerId) {
            related = state.entries.filter(function (item) {
                return item.ownerId === entry.ownerId && item.id !== entry.id;
            });
            title = "同一条目的其他文字";
            hint = "这些文字同属一个 " + (entry.ownerType || "条目") + "，点击即可切换。";
        }

        refs.relatedList.replaceChildren();
        if (!related.length) {
            refs.relatedSection.hidden = true;
            return;
        }
        refs.relatedSection.hidden = false;
        refs.relatedTitle.textContent = title;
        refs.relatedHint.textContent = hint;

        related.slice(0, 8).forEach(function (item) {
            var card = makeEl("button", "related-card");
            card.type = "button";
            card.dataset.relatedId = item.id;
            var top = makeEl("span", "related-top");
            var label = makeEl("span", "related-title");
            if (item.area === "languages") {
                label.appendChild(makeEl("span", "", item.languageName || item.language || "未知语言"));
            } else {
                label.appendChild(makeEl("span", "", FIELD_LABELS[item.field] || item.field));
            }
            if (item.draft !== item.baseline) {
                label.appendChild(makeEl("i", "related-dirty-dot"));
            }
            top.appendChild(label);
            var arrow = makeEl("span", "related-arrow", "↗");
            arrow.setAttribute("aria-hidden", "true");
            top.appendChild(arrow);
            card.appendChild(top);
            var preview = singleLinePreview(item.draft);
            card.appendChild(makeEl("span", "related-text" + (preview ? "" : " is-empty"), preview || "（空）"));
            refs.relatedList.appendChild(card);
        });
    }

    function renderEditor(options) {
        var opts = options || {};
        var entry = currentEntry();
        if (!entry) {
            refs.editorView.hidden = true;
            refs.emptyEditor.hidden = false;
            return;
        }
        refs.editorView.hidden = false;
        refs.emptyEditor.hidden = true;
        if (opts.syncText) {
            refs.textInput.value = entry.draft;
        }

        var dirty = entry.draft !== entry.baseline;
        var saving = state.savingId === entry.id;
        var validation = validateText(entry);
        var invalid = validation.errors.length > 0;

        refs.crumbArea.textContent = AREA_LABELS[entry.area] || "文字";
        refs.crumbFile.textContent = entry.file;
        refs.crumbFile.title = entry.file;
        refs.crumbLine.textContent = "第 " + entry.line + " 行";

        refs.entryTitle.textContent = getEntryTitle(entry);
        refs.entryTitle.classList.toggle("is-key", entry.area === "languages");
        refs.entryKind.replaceChildren();
        refs.entryKind.className = "kind-badge is-editor";
        var badgeInfo = getBadge(entry);
        refs.entryKind.dataset.tone = badgeInfo.tone;
        refs.entryKind.textContent = badgeInfo.text;

        if (entry.area === "languages") {
            refs.entrySubtitle.textContent = "这条文字按语言分别保存，同词条的其它语言可在下方切换对照。";
        } else if (entry.area === "about") {
            refs.entrySubtitle.textContent = "显示在 RimWorld 的 Mod 列表与详情中。";
        } else {
            refs.entrySubtitle.textContent = [entry.ownerType, entry.ownerDef].filter(Boolean).join(" · ") ||
                "属于这个 Mod 的一条可见文字。";
        }

        renderMeta(entry);
        renderXmlHelp(entry);
        refs.fieldName.textContent = entry.area === "languages" ? entry.key : "<" + entry.xmlTag + ">";
        refs.charCount.textContent = Array.from(entry.draft).length + " 字符";
        refs.textInput.disabled = !entry.editable;
        refs.textInput.readOnly = saving;
        refs.textInput.classList.toggle("is-dirty", dirty);

        var statusText = "未修改";
        var statusClass = "";
        if (!entry.editable) {
            statusText = "只读";
            statusClass = "is-readonly";
        } else if (dirty) {
            statusText = entry.saveError ? "保存未完成" : "有未保存修改";
            statusClass = "is-dirty";
        } else if (entry.savedAt) {
            statusText = "已保存";
            statusClass = "is-saved";
        }
        refs.entryStatus.className = "status-pill" + (statusClass ? " " + statusClass : "");
        refs.entryStatus.textContent = statusText;
        if (entry.savedAt && !dirty) {
            refs.entryStatus.title = "最近保存于 " + entry.savedAt;
        } else {
            refs.entryStatus.removeAttribute("title");
        }

        renderValidation(entry);
        refs.resetButton.disabled = !dirty || saving;
        refs.saveButton.disabled = !dirty || invalid || saving || !entry.editable;
        refs.saveButtonLabel.textContent = saving ? "保存中…" : "保存修改";
        refs.saveButton.setAttribute("aria-busy", saving ? "true" : "false");

        autoGrow();
        renderRelated(entry);
    }

    function selectEntry(id, options) {
        var opts = options || {};
        var entry = state.entryMap.get(id);
        if (!entry) {
            return;
        }
        if (opts.revealInList && !getVisibleEntries().some(function (item) { return item.id === id; })) {
            state.query = "";
            refs.searchInput.value = "";
            if (entry.area === "languages") {
                state.filter = "languages";
                state.language = entry.language || "all";
            } else {
                state.filter = entry.area;
                state.language = "all";
            }
            updateFilterControls();
        }
        state.selectedId = id;
        refs.textInput.value = entry.draft;
        setHashForEntry(id);
        renderEditor({ syncText: true });
        renderList(true);
        if (opts.revealInList) {
            var rows = refs.entryList.querySelectorAll("[data-entry-id]");
            var active = null;
            for (var i = 0; i < rows.length; i += 1) {
                if (rows[i].dataset.entryId === id) {
                    active = rows[i];
                    break;
                }
            }
            if (active) {
                active.scrollIntoView({ block: "nearest" });
            }
        }
        if (opts.scrollToEditor && window.matchMedia("(max-width: 880px)").matches) {
            refs.editorShell.scrollIntoView({ behavior: "smooth", block: "start" });
        }
    }

    function showLoadingState(message) {
        refs.loadingState.hidden = false;
        refs.fatalState.hidden = true;
        refs.emptyEditor.hidden = true;
        refs.editorView.hidden = true;
        if (message) {
            refs.loadingState.querySelector("h2").textContent = message;
        }
    }

    function showFatalState(message) {
        refs.loadingState.hidden = true;
        refs.fatalState.hidden = false;
        refs.emptyEditor.hidden = true;
        refs.editorView.hidden = true;
        refs.fatalMessage.textContent = message || "请确认工具仍在运行，然后重试。";
    }

    function renderParseWarnings() {
        if (!state.errors.length) {
            refs.parseWarnings.hidden = true;
            refs.parseWarnings.textContent = "";
            return;
        }
        var details = state.errors.slice(0, 2).map(function (item) {
            return item.file;
        }).join("、");
        refs.parseWarnings.textContent = "有 " + state.errors.length + " 个文件未能读取（" + details +
            "）。这些文件里的文字没有列出，其他条目仍可正常编辑。";
        refs.parseWarnings.hidden = false;
    }

    function applyWorkspace(data) {
        var previousSelected = state.selectedId;
        state.mod = data.mod || {};
        state.files = data.files || [];
        state.errors = data.errors || [];
        state.entries = (data.entries || []).map(function (raw) {
            return Object.assign({}, raw, {
                draft: raw.text,
                baseline: raw.text,
                savedAt: null,
                saveError: null
            });
        });
        state.entryMap = new Map();
        state.entries.forEach(function (entry) {
            state.entryMap.set(entry.id, entry);
        });
        state.loaded = true;
        state.savingId = null;

        var modName = state.mod.name || "RimWorld Mod";
        document.title = modName + " · DMS2 文字工坊";
        refs.brandSubtitle.textContent = modName + " · Mod 文字查看与修改";
        refs.brandSubtitle.title = state.mod.packageId ? "Package ID: " + state.mod.packageId : "";
        refs.statEntries.textContent = String(state.entries.length);
        refs.statFiles.textContent = String(state.files.length);
        renderParseWarnings();
        updateFilterCounts();

        var oldFilter = state.filter;
        if (!state.entries.some(function (entry) { return entry.area === oldFilter; }) && oldFilter !== "all") {
            state.filter = "all";
            state.language = "all";
        }
        updateFilterControls();

        var candidates = [previousSelected, readHashEntryId()];
        var chosenId = null;
        for (var i = 0; i < candidates.length; i += 1) {
            if (candidates[i] && state.entryMap.has(candidates[i])) {
                chosenId = candidates[i];
                break;
            }
        }
        if (!chosenId && state.entries.length) {
            chosenId = state.entries[0].id;
        }

        refs.loadingState.hidden = true;
        refs.fatalState.hidden = true;
        state.selectedId = chosenId;
        if (chosenId) {
            setHashForEntry(chosenId);
            refs.textInput.value = currentEntry().draft;
            refs.editorView.hidden = false;
            refs.emptyEditor.hidden = true;
            renderEditor({ syncText: true });
        } else {
            refs.editorView.hidden = true;
            refs.emptyEditor.hidden = false;
        }
        renderList(false);
    }

    async function loadWorkspace(options) {
        var opts = options || {};
        if (state.refreshLoading) {
            return;
        }
        state.refreshLoading = true;
        refs.refreshButton.disabled = true;
        refs.refreshButton.classList.add("is-loading");
        refs.refreshLabel.textContent = "读取中";
        if (opts.initial) {
            refs.loadingState.querySelector("h2").textContent = "正在读取 Mod 文字…";
            showLoadingState("正在读取 Mod 文字…");
            refs.resultSummary.textContent = "正在读取…";
            refs.parseWarnings.hidden = true;
        }

        try {
            var response = await fetch("/api/entries", {
                method: "GET",
                cache: "no-store",
                headers: { "Accept": "application/json" }
            });
            var data = null;
            try {
                data = await response.json();
            } catch (_jsonError) {
                data = null;
            }
            if (!response.ok) {
                throw new Error((data && data.error) || ("读取失败（HTTP " + response.status + "）"));
            }
            if (!data || !Array.isArray(data.entries)) {
                throw new Error("工具返回了无法识别的数据。");
            }
            applyWorkspace(data);
            if (!opts.initial) {
                showToast("已重新读取 Mod 文件。", "info");
            }
        } catch (error) {
            var message = (error && error.message) || "无法连接到文字工具。";
            if (!state.loaded) {
                refs.resultSummary.textContent = "读取失败";
                showFatalState(message + " 请确认启动工具的终端窗口仍然开着，然后重试。");
            } else {
                showToast("刷新失败：" + message, "error");
            }
        } finally {
            state.refreshLoading = false;
            refs.refreshButton.disabled = false;
            refs.refreshButton.classList.remove("is-loading");
            refs.refreshLabel.textContent = "刷新";
        }
    }

    function askConfirm(options) {
        if (pendingConfirmResolve) {
            pendingConfirmResolve(false);
            pendingConfirmResolve = null;
        }
        refs.confirmTitle.textContent = options.title;
        refs.confirmMessage.textContent = options.message;
        refs.confirmOk.textContent = options.okLabel || "继续";
        refs.confirmCancel.textContent = options.cancelLabel || "取消";
        refs.confirmDialog.returnValue = "cancel";
        return new Promise(function (resolve) {
            pendingConfirmResolve = resolve;
            refs.confirmDialog.showModal();
        });
    }

    function closeConfirm(result) {
        refs.confirmDialog.returnValue = result;
        refs.confirmDialog.close();
    }

    function applySaveResult(data) {
        if (!data || !data.entry || !data.file || !Array.isArray(data.fileEntries)) {
            throw new Error("工具返回了无法识别的保存结果。");
        }
        var savedId = data.entry.id;
        var incoming = new Map();
        data.fileEntries.forEach(function (item) {
            incoming.set(item.id, item);
        });
        state.entries.forEach(function (entry) {
            if (entry.file !== data.file.path) {
                return;
            }
            var fresh = incoming.get(entry.id);
            if (!fresh) {
                return;
            }
            var wasDirty = entry.id !== savedId && entry.draft !== entry.baseline;
            Object.assign(entry, fresh);
            if (entry.id === savedId) {
                entry.draft = fresh.text;
                entry.baseline = fresh.text;
                entry.savedAt = data.savedAt;
                entry.saveError = null;
            } else if (!wasDirty) {
                entry.draft = fresh.text;
                entry.baseline = fresh.text;
            }
        });
        state.files.forEach(function (file) {
            if (file.path === data.file.path) {
                file.hash = data.file.hash;
            }
        });
        var selected = currentEntry();
        if (selected && selected.id === savedId) {
            refs.textInput.value = selected.draft;
            autoGrow();
        }
    }

    async function saveCurrent() {
        var entry = currentEntry();
        if (!entry || state.savingId || !entry.editable) {
            return;
        }
        if (entry.draft === entry.baseline) {
            return;
        }
        var validation = validateText(entry);
        if (validation.errors.length) {
            renderEditor();
            return;
        }

        var savingEntry = entry;
        state.savingId = entry.id;
        entry.saveError = null;
        renderEditor();
        renderList(true);

        try {
            var response = await fetch("/api/entry", {
                method: "PUT",
                cache: "no-store",
                headers: {
                    "Content-Type": "application/json",
                    "Accept": "application/json",
                    "X-Editor-Token": TOKEN
                },
                body: JSON.stringify({
                    file: entry.file,
                    id: entry.id,
                    text: entry.draft,
                    expectedFileHash: entry.fileHash,
                    expectedText: entry.baseline
                })
            });
            var data = null;
            try {
                data = await response.json();
            } catch (_jsonError) {
                data = null;
            }
            if (!response.ok) {
                var requestError = new Error((data && data.error) || ("保存失败（HTTP " + response.status + "）"));
                requestError.status = response.status;
                throw requestError;
            }
            applySaveResult(data);
            showToast(
                data.changed ? "已保存，原文件已自动备份。重启或重新加载游戏后生效。" : "文字没有变化，文件未改动。",
                "success"
            );
        } catch (error) {
            savingEntry.saveError = (error && error.message) || "保存失败，请稍后重试。";
            showToast(savingEntry.saveError, "error");
        } finally {
            if (state.savingId === savingEntry.id) {
                state.savingId = null;
            }
            renderEditor();
            renderList(true);
        }
    }

    function restoreCurrentDraft() {
        var entry = currentEntry();
        if (!entry || entry.draft === entry.baseline || state.savingId) {
            return;
        }
        entry.draft = entry.baseline;
        entry.saveError = null;
        refs.textInput.value = entry.draft;
        autoGrow();
        renderEditor({ syncText: true });
        renderList(true);
        showToast("已放弃未保存的修改，恢复到上次保存的内容。", "info");
    }

    async function handleRefreshClick() {
        if (state.refreshLoading) {
            return;
        }
        if (!state.loaded) {
            await loadWorkspace({ initial: true });
            return;
        }
        var dirty = dirtyEntries();
        if (dirty.length) {
            var confirmed = await askConfirm({
                title: "放弃未保存的修改？",
                message: "重新读取会丢弃 " + dirty.length + " 条尚未保存的修改，并显示磁盘上的最新内容。",
                okLabel: "重新读取",
                cancelLabel: "取消"
            });
            if (!confirmed) {
                return;
            }
        }
        await loadWorkspace();
    }

    function isTypingTarget(target) {
        if (!target) {
            return false;
        }
        var tag = (target.tagName || "").toLowerCase();
        return tag === "input" || tag === "textarea" || tag === "select" || target.isContentEditable;
    }

    function bindEvents() {
        refs.shortcutHint.textContent = isMac ? "⌘ S 保存" : "Ctrl S 保存";

        refs.searchInput.addEventListener("input", function () {
            state.query = refs.searchInput.value;
            renderList(false);
        });

        filterButtons.forEach(function (button) {
            button.addEventListener("click", function () {
                var nextFilter = button.dataset.filter;
                state.filter = nextFilter;
                if (nextFilter !== "languages") {
                    state.language = "all";
                }
                updateFilterControls();
                renderList(false);
            });
        });

        languageButtons.forEach(function (button) {
            button.addEventListener("click", function () {
                state.language = button.dataset.language;
                updateFilterControls();
                renderList(false);
            });
        });

        refs.entryList.addEventListener("click", function (event) {
            var item = event.target.closest("[data-entry-id]");
            if (!item) {
                return;
            }
            selectEntry(item.dataset.entryId, { scrollToEditor: true });
        });

        refs.relatedList.addEventListener("click", function (event) {
            var item = event.target.closest("[data-related-id]");
            if (!item) {
                return;
            }
            selectEntry(item.dataset.relatedId, { revealInList: true });
        });

        refs.textInput.addEventListener("input", function () {
            var entry = currentEntry();
            if (!entry || state.savingId === entry.id) {
                return;
            }
            entry.draft = refs.textInput.value;
            entry.saveError = null;
            autoGrow();
            renderEditor();
            renderList(true);
        });

        refs.resetButton.addEventListener("click", restoreCurrentDraft);
        refs.saveButton.addEventListener("click", saveCurrent);
        refs.refreshButton.addEventListener("click", handleRefreshClick);
        refs.retryButton.addEventListener("click", function () {
            loadWorkspace({ initial: true });
        });

        refs.confirmCancel.addEventListener("click", function () {
            closeConfirm("cancel");
        });
        refs.confirmOk.addEventListener("click", function () {
            closeConfirm("confirm");
        });
        refs.confirmDialog.addEventListener("close", function () {
            if (pendingConfirmResolve) {
                var resolve = pendingConfirmResolve;
                pendingConfirmResolve = null;
                resolve(refs.confirmDialog.returnValue === "confirm");
            }
        });
        refs.confirmDialog.addEventListener("click", function (event) {
            if (event.target !== refs.confirmDialog) {
                return;
            }
            var rect = refs.confirmDialog.getBoundingClientRect();
            var outside = event.clientX < rect.left || event.clientX > rect.right ||
                event.clientY < rect.top || event.clientY > rect.bottom;
            if (outside) {
                closeConfirm("cancel");
            }
        });

        document.addEventListener("keydown", function (event) {
            var modifier = event.metaKey || event.ctrlKey;
            if (refs.confirmDialog.open) {
                if (modifier && String(event.key).toLowerCase() === "s") {
                    event.preventDefault();
                }
                return;
            }
            if (modifier && String(event.key).toLowerCase() === "s") {
                event.preventDefault();
                saveCurrent();
                return;
            }
            if (event.key === "/" && !modifier && !event.altKey && !isTypingTarget(event.target) &&
                !refs.confirmDialog.open) {
                event.preventDefault();
                refs.searchInput.focus();
                refs.searchInput.select();
            }
        });

        window.addEventListener("beforeunload", function (event) {
            if (dirtyEntries().length) {
                event.preventDefault();
                event.returnValue = "";
            }
        });

        window.addEventListener("resize", autoGrow);
    }

    bindEvents();
    loadWorkspace({ initial: true });
})();
