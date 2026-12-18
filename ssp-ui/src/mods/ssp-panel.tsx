// 模组的主界面。职责：工具栏入口按钮、建筑面板（页签 / 搜索 / 筛选 / 只渲染可见几行的网格）和筛选面板。
// 位置：由 index.tsx 把 SSPToolbarIcon 登记为对原版工具栏按钮的扩展；数据来自 C# 推送的 ssp.catalog，点条目触发 ssp.select。
// 注意（改这里之前必读）：①列表只渲染可见的两行加一行缓冲，不要直接渲染全部两千多条；
//   ②状态分两处放——目录缓存、搜索词、筛选条件在模块级（persisted），面板开关、筛选面板开关、选中项在宿主组件里；
//   ③外层容器是自绘的，不要换成 cs2/ui 的 Panel，它会给内容再套一层滚动条。
// 相关：optional-ail-icons.ts（条目图标）、SceneryPloppableUISystem.cs（绑定的 C# 一侧）、Localization/LocaleSSP.cs。

import React from "react";
import classNames from "classnames";
import { Button, Panel, Portal, Tooltip } from "cs2/ui";
import { getModule, ModuleRegistryExtend } from "cs2/modding";
import { Theme } from "cs2/bindings";
import { useLocalization } from "cs2/l10n";
import { InputActionConsumer } from "cs2/input";
import { useOptionalAilIcons } from "./optional-ail-icons";
import sspIcon from "./icons/ssp-icon.svg";
import zoneResidential from "./icons/zone-residential.svg";
import zoneCommercial from "./icons/zone-commercial.svg";
import zoneIndustrial from "./icons/zone-industrial.svg";
import zoneOffice from "./icons/zone-office.svg";
import zoneGeneric from "./icons/zone-generic.svg";

/* ---------- 类型 ---------- */
interface CatalogItem {
    i: number; n: string; rn: string; si: boolean;
    z: string; d: string; l: number; w: number; dp: number;
    /** 混合型住宅（住宅 + 可售卖/可制造） */
    mx: boolean;
    /** 风格："EU" / "NA" / "" */
    st: string;
    /** 预拼接的小写搜索串（n + rn）：搜索时不再对 2000 条逐次 toLowerCase */
    sb: string;
}
interface CatalogPayload { total: number; complete: boolean; items: any[]; compact?: boolean; }
interface FilterState { z: string; s: string; d: string; l: number; w: number; dp: number; }

const ZONE_TABS: { key: string; labelKey: string; icon: string }[] = [
    { key: "", labelKey: "All", icon: "Media/Tools/Snap Options/All.svg" },
    { key: "Residential", labelKey: "Residential", icon: "Media/Game/Icons/ZoneResidential.svg" },
    { key: "MixedHousing", labelKey: "MixedHousing", icon: "Media/Game/Icons/ZoneResidentialMixed.svg" },
    { key: "Commercial", labelKey: "Commercial", icon: "Media/Game/Icons/ZoneCommercial.svg" },
    { key: "Office", labelKey: "Office", icon: "Media/Game/Icons/ZoneOffice.svg" },
    { key: "Industrial", labelKey: "Industrial", icon: "Media/Game/Icons/ZoneIndustrial.svg" },
    { key: "Education", labelKey: "Education", icon: "Media/Game/Icons/Education.svg" },
    { key: "Healthcare", labelKey: "Healthcare", icon: "Media/Game/Icons/Healthcare.svg" },
    { key: "Garbage", labelKey: "Garbage", icon: "Media/Game/Icons/Garbage.svg" },
    { key: "FireRescue", labelKey: "FireRescue", icon: "Media/Game/Icons/FireSafety.svg" },
    { key: "PoliceAdmin", labelKey: "PoliceAdmin", icon: "Media/Game/Icons/Police.svg" },
    { key: "Communications", labelKey: "Communications", icon: "Media/Game/Icons/Communications.svg" },
    { key: "Transportation", labelKey: "Transportation", icon: "Media/Game/Icons/Transportation.svg" },
    { key: "Parks", labelKey: "Parks", icon: "Media/Game/Icons/ParksAndRecreation.svg" },
];
/** 分区页签：密度/等级两行筛选仅在这类页签下显示且生效 */
const ZONED_TABS = ["Residential", "MixedHousing", "Commercial", "Office", "Industrial"];
/** 风格行仅在这三个页签下显示且生效（办公/工业实际表现无风格区分，住宅/商业有） */
const STYLE_TABS = ["Residential", "MixedHousing", "Commercial"];
/** 服务页签（条目 Zone 值即页签 key；小字与图标规则据此判定） */
const SERVICE_ZONES = ["Education", "Healthcare", "Garbage", "FireRescue", "PoliceAdmin", "Communications", "Transportation", "Parks"];
/** 风格/密度/等级只在分区页签下生效；隐藏时已选值保留但不参与过滤（切回自动恢复） */
const zonedFilterActive = (z: string) => ZONED_TABS.includes(z);
/** 风格筛选：欧美 / 北美（按 prefab 名前缀，C# 侧已归好类） */
const STYLE_OPTS: { key: string; labelKey: string }[] = [
    { key: "", labelKey: "All" },
    { key: "EU", labelKey: "European" },
    { key: "NA", labelKey: "NorthAmerican" },
];
const DENSITY_OPTS = ["", "Low", "Medium", "High", "Signature"];
const DENSITY_LABEL = (L: LFn): Record<string, string> =>
    ({ "": L("All"), Low: L("Low"), Medium: L("Medium"), High: L("High"), Signature: L("Signature") });
// 只保留 1/3/5 级：2 级外观与 1 级相同、4 级与 3 级相同（C# 侧也已按此裁剪目录）
const LEVEL_OPTS = [0, 1, 3, 5];
/** 面宽/进深选项；GT_SIZE=-1 是「>6」哨兵值（尺寸均为正数，-1 无歧义） */
const GT_SIZE = -1;
const SIZE_OPTS = [0, 1, 2, 3, 4, 5, 6, GT_SIZE];

/* 内置分区图标：随模组打包（coui://ui-mods/images/...），一定加载成功、无渲染开销 */
const ZONE_ICONS: Record<string, string> = {
    Residential: zoneResidential,
    Commercial: zoneCommercial,
    Industrial: zoneIndustrial,
    Office: zoneOffice,
};
const iconForZone = (z: string) => ZONE_ICONS[z] ?? zoneGeneric;

/* ---------- 本地化：走游戏本地化字典（C# 已 AddSource 注入 SSP.LABEL[...]） ---------- */
const FALLBACK_EN: Record<string, string> = {
    Title: "Static Scenery Buildings",
    Search: "Search buildings (display or internal name)",
    Filters: "Filters", FiltersActive: "Filters ●",
    All: "All", Residential: "Residential", Commercial: "Commercial", Industrial: "Industrial", Office: "Office",
    Matched: "Matched {0} / {1} buildings",
    Catalog: "Building catalog… {0} so far",
    Rows: "Scroll to browse (rows {0}-{1} of {2})",
    Hint: "Click an item to place. Left-click to keep placing, Esc to exit.",
    FilterTitle: "Filters", Style: "Style", Density: "Density", Level: "Level", Width: "Width", Depth: "Depth",
    Low: "Low", Medium: "Medium", High: "High",
    MixedHousing: "Mixed Housing", European: "European", NorthAmerican: "North American",
    FilterNote: "Applies on top of the search box; closing this panel keeps the selection.",
    LevelNote: "Levels 2 and 4 look identical to 1 and 3, so they are not listed separately.",
    Signature: "Signature",
    Education: "Education", Healthcare: "Healthcare", FireRescue: "Fire & Rescue", PoliceAdmin: "Police & Admin",
    Communications: "Communications", Transportation: "Transportation", Parks: "Parks", Garbage: "Garbage",
    LayoutOneRow: "1 row", LayoutTwoRows: "2 rows",
    LayoutNote: "Switch between one and two rows of buildings in the panel.",
    SearchShort: "Search",
    LocateHint: "{0} placed on the map. Click to locate the next one.",
};

type LFn = (key: string, a0?: any, a1?: any, a2?: any) => string;

/**
 * 用游戏本地化控制器取值：C# 侧把词条注册进游戏字典，
 * 选项里切换语言时字典切换 → translate 返回新语言文本。
 * 组件重新渲染时就会跟着变（面板开关、任何状态变化都会重渲染）。
 */
function useText(): LFn {
    const { translate } = useLocalization();
    return React.useCallback<LFn>((key, a0, a1, a2) => {
        const fallback = FALLBACK_EN[key] ?? key;
        let text = fallback;
        try {
            text = (translate as any)(`SSP.LABEL[${key}]`, fallback) ?? fallback;
        } catch {
            text = fallback;
        }
        // {0}/{1}/{2} 占位替换
        const args = [a0, a1, a2];
        return text.replace(/\{(\d)\}/g, (m, i) => (args[Number(i)] === undefined ? m : String(args[Number(i)])));
    }, [translate]);
}

/* 网格/窗口参数（与 Find It 观感对齐：5 列可见，滚轮翻页） */
const COLS = 5;            // 每行条目数
const DEFAULT_ROWS = 2;    // 默认可见行数；面板底部的开关可以切成 1 行，选择由 C# 保存
const GAP = 6;             // 条目间距（rem）
const ROW_H = 150;         // 单行高度（rem）
// 面板背景：接近不透明的纯色（不用 backdrop-filter，避免整块离屏合成掉帧）
const PANEL_BG = "rgba(16,19,29,0.97)";
const PANEL_W = 700;       // 面板宽度（rem，Find It 量级）
const GRID_W = PANEL_W - 20 - 14; // 去掉内边距 20 与滚动条 8+间距 6
// 固定格子宽度：最后一行不足 5 个时也不允许被拉宽（保持与文本换行格子同样大小）
const TILE_W = (GRID_W - (COLS - 1) * GAP) / COLS;
// 搜索框宽度：约两个条目那么宽（用户定的），不占满整行
const SEARCH_W = 2 * TILE_W + GAP;

/* 搜索框的紧凑尺寸（原版 TextInput 和自绘回退共用）。
 * 尺寸照原版编辑器搜索框的规格：字号 fontSizeS（14rem）、行高 1.25 倍、上下内边距 4rem，整体约 27rem 高，
 * 比浏览器默认的输入框矮三分之一左右；配色沿用面板原来的输入框颜色。
 * 不直接套原版那个样式类，是因为它聚焦时的边框是编辑器界面的黄绿色，放进这个蓝色调的面板会突兀。 */
const SEARCH_INPUT_STYLE: React.CSSProperties = {
    width: "100%", boxSizing: "border-box", flex: 1, minWidth: 0,
    fontSize: "var(--fontSizeS)", lineHeight: 1.25, padding: "4rem 8rem",
    color: "#f0fbff", backgroundColor: "#141b22", border: "1rem solid #3d5064",
    borderRadius: "3rem", outline: "none",
};

/* ---------- 模块级持久状态：面板关闭重开不丢（搜索词 + 筛选 + 整份目录缓存） ---------- */
const persisted = {
    query: "" as string,
    filter: { z: "", s: "", d: "", l: 0, w: 0, dp: 0 } as FilterState,
    // 目录只由 C# 推送一次；这里缓存整份，重开面板零等待
    items: [] as CatalogItem[],
    total: 0,
    complete: false,
    // 单行布局（面板只显示 1 行建筑）。初值取自 C# 保存的设置，随目录一起带过来；这里缓存只为重开面板零等待。
    // compactKnown：本游戏进程里是否已经拿到过布局值（拿到或玩家切过之后，就不再用目录里带的值覆盖）
    compact: false,
    compactKnown: false,
    // 每种建筑已放置了多少（目录下标 → 数量），决定条目左上角的定位按钮显不显示。
    // C# 在面板打开时统计并推送；这里缓存上一次的结果，只为重开面板时按钮不闪
    placed: {} as Record<number, number>,
};

/** 目录原始条目 → UI 条目（预拼小写搜索串，避免每次按键对 2000 条反复 toLowerCase） */
function toItem(raw: any): CatalogItem {
    const name = raw?.n ?? "";
    const rawName = raw?.rn ?? "";
    return {
        i: raw?.i ?? 0, n: name, rn: rawName, si: !!raw?.si,
        z: raw?.z ?? "", d: raw?.d ?? "", l: raw?.l ?? 0, w: raw?.w ?? 0, dp: raw?.dp ?? 0,
        mx: !!raw?.mx, st: raw?.st ?? "",
        sb: (name + "\n" + rawName).toLowerCase(),
    };
}

/** 前端筛选：搜索词 + 页签(z) + 风格(s) + 密度(d) + 等级(l) + 面宽(w) + 进深(dp) */
function matchesFilter(it: CatalogItem, f: FilterState, query: string): boolean {
    // 「住宅」只显示纯住宅，「混合型住宅」只显示混合型（C# 已按 IsMixed 分类）
    if (f.z === "Residential") { if (it.z !== "Residential" || it.mx) return false; }
    else if (f.z === "MixedHousing") { if (it.z !== "Residential" || !it.mx) return false; }
    else if (f.z && it.z !== f.z) return false;
    // 密度/等级仅分区页签下生效；风格仅住宅/混合/商业生效（办公/工业无风格区分）；
    // 隐藏即暂停（已选值保留），面宽/进深恒生效
    if (zonedFilterActive(f.z)) {
        if (f.d && it.d !== f.d) return false;
        if (f.l > 0 && it.l !== f.l) return false;
    }
    if (STYLE_TABS.includes(f.z)) {
        if (f.s && it.st !== f.s) return false;
    }
    if (f.w === GT_SIZE) { if (it.w <= 6) return false; }
    else if (f.w > 0 && it.w !== f.w) return false;
    if (f.dp === GT_SIZE) { if (it.dp <= 6) return false; }
    else if (f.dp > 0 && it.dp !== f.dp) return false;
    if (query && it.sb.indexOf(query) < 0) return false;
    return true;
}

/* ---------- 原版 TextInput 取用 ----------
 * 为什么绕这一圈：cs2/ui 没有导出输入框组件，但原版界面里有一个。
 * 游戏把界面模块登记在一个全局注册表里，这里按路径把它取出来用，
 * 这样搜索框的外观、焦点行为都和原版一致；万一取不到，调用方会退回自绘的 <input>。 */
function useVanillaTextInput(): any {
    const [comp, setComp] = React.useState<any>(null);
    React.useEffect(() => {
        try {
            const modding = (window as any)["cs2/modding"];
            const mr = (modding as any)?.moduleRegistry ?? (window as any).moduleRegistry;
            const mod = mr?.registry?.get?.("game-ui/common/input/text/text-input.tsx");
            if (mod?.TextInput) setComp(() => mod.TextInput);
        } catch (e) {
            console.error("[SSP] registry TextInput lookup failed: " + e);
        }
    }, []);
    return comp;
}

/* ---------- 原版带标签开关取用 ----------
 * cs2/ui 没有导出开关。原版设置页用的是模块注册表里的 SwitchToggle：一段标签文字（开、关各一句）
 * 加一条滑轨，自带点击音效。它的样式类名带哈希，也要在运行时取。
 * 两者任一取不到（游戏更新改了路径）就退回下面的自绘开关：功能不变，只是外观略有差别。 */
function safeGetModule(path: string, name: string): any {
    try {
        return getModule(path, name);
    } catch {
        return undefined;
    }
}
const VanillaSwitch: any = safeGetModule("game-ui/common/input/toggle/switch-toggle/switch-toggle.tsx", "SwitchToggle");
const VanillaSwitchTheme: any = safeGetModule(
    "game-ui/common/input/toggle/switch-toggle/switch-toggle.module.scss", "classes");
// Gameface 只把 console.error 转发到 Player.log，所以排障信息沿用 error 级别并注明「非错误」
console.error("[SSP] info: vanilla SwitchToggle " + (VanillaSwitch && VanillaSwitchTheme ? "available" : "missing, using fallback") + " (not an error)");

/** 面板底部的单行 / 双行开关：能用原版组件就用原版，否则自绘。标签直接显示当前模式。 */
function LayoutSwitch(props: { checked: boolean; trueText: string; falseText: string; onChange: (next: boolean) => void }) {
    const { checked, trueText, falseText, onChange } = props;
    if (VanillaSwitch && VanillaSwitchTheme) {
        // 原版的圆点比滑轨宽，会探出滑轨左缘 5rem。原版设置页里标签和滑轨隔着整行所以碰不到，
        // 我们这里两者紧挨着，必须留出间距，否则圆点会压住标签的最后一个字（实测）
        return (
            // 关着时的滑轨底色取自原版的 --commonBlack（纯黑），放在本面板的深色底上几乎看不见、只剩白色圆点（用户实测）。
            // 在外层把这个变量换成面板通用的深灰蓝：这个组件里只有滑轨用到它，圆点和标签不受影响
            <div style={{ "--commonBlack": "#3d5064" } as React.CSSProperties & Record<string, string>}>
                <VanillaSwitch checked={checked} trueText={trueText} falseText={falseText} onChange={onChange}
                    style={{ columnGap: "10rem" }} />
            </div>
        );
    }

    // 自绘回退：颜色一律用实色（Gameface 首帧不渲染带 transition 的内联底色）
    const [hover, setHover] = React.useState(false);
    return (
        <div
            onMouseEnter={() => setHover(true)}
            onMouseLeave={() => setHover(false)}
            onClick={() => onChange(!checked)}
            style={{ display: "flex", alignItems: "center", gap: "6rem", cursor: "pointer", opacity: hover ? 1 : 0.9 }}
        >
            <span style={{ color: "#f0fbff", fontSize: "10rem", whiteSpace: "nowrap" }}>{checked ? trueText : falseText}</span>
            <div style={{ width: "28rem", height: "14rem", borderRadius: "7rem", backgroundColor: checked ? "#4bc3f1" : "#3d5064", position: "relative" }}>
                <div style={{
                    position: "absolute", top: "2rem", left: checked ? "16rem" : "2rem",
                    width: "10rem", height: "10rem", borderRadius: "5rem", backgroundColor: "#f0fbff",
                }} />
            </div>
        </div>
    );
}

/* ---------- 错误边界 ----------
 * 面板是嵌在游戏界面里渲染的：面板里任何一处渲染抛异常，如果不拦住，
 * 会连着把外层工具栏甚至整个游戏界面一起带崩。这里把错误限制在面板内部，
 * 只在面板位置显示一行提示，其余界面不受影响。 */
class ErrorBoundary extends React.Component<{ children: React.ReactNode }, { error: string | null }> {
    state = { error: null as string | null };
    static getDerivedStateFromError(err: any) { return { error: String(err?.message ?? err) }; }
    componentDidCatch(err: any) { console.error("[SSP] panel render error: " + (err?.stack ?? err)); }
    render() {
        if (this.state.error) {
            return <div style={{ padding: "10rem", color: "#ffcb00", fontSize: "14rem" }}>SSP 面板错误: {this.state.error}</div>;
        }
        return this.props.children as any;
    }
}

/* ---------- 小控件 ---------- */
/**
 * 关闭按钮：原版 <Button variant="icon" src="Close.svg"> 在自绘面板容器里拿不到主题色，
 * 图标渲染成近乎黑色（几乎看不见）。这里直接画一个 26rem 的方形热区，用 brightness(0) invert(1)
 * 把原版深色 Close.svg 强制转成白色，与筛选面板（原版 Panel）的关闭按钮观感一致。
 */
function PanelClose(props: { onClose: () => void }) {
    const [hover, setHover] = React.useState(false);
    return (
        <div
            role="button"
            onClick={props.onClose}
            onMouseEnter={() => setHover(true)}
            onMouseLeave={() => setHover(false)}
            style={{
                width: "32rem", height: "32rem", flex: "0 0 auto",
                display: "flex", alignItems: "center", justifyContent: "center",
                cursor: "pointer", borderRadius: "3rem",
                backgroundColor: hover ? "rgba(255,255,255,0.14)" : "transparent",
                opacity: hover ? 1 : 0.85,
            }}
        >
            <img
                src="Media/Glyphs/Close.svg"
                alt=""
                style={{ width: "20rem", height: "20rem", filter: "brightness(0) invert(1)" }}
            />
        </div>
    );
}
function Chip(props: { label: string; active: boolean; onClick: () => void }) {
    const { label, active, onClick } = props;
    const [hover, setHover] = React.useState(false);
    const bg = active ? "#4bc3f1" : hover ? "rgba(75,195,241,0.25)" : "rgba(34,49,65,0.9)";
    return (
        <div
            onMouseEnter={() => setHover(true)} onMouseLeave={() => setHover(false)} onClick={onClick}
            style={{
                padding: "4rem 12rem", borderRadius: "12rem", cursor: "pointer",
                backgroundColor: bg, color: active ? "#141b22" : "#f0fbff",
                fontSize: "12rem", whiteSpace: "nowrap", border: "1rem solid rgba(75,195,241,0.35)",
            }}
        >{label}</div>
    );
}

/** 图标页签：与 Chip 同款选中蓝底；悬停 Tooltip 显示原名（原版图标为白色填充，深/蓝底均清晰） */
function IconTab(props: { icon: string; label: string; active: boolean; onClick: () => void }) {
    const { icon, label, active, onClick } = props;
    const [hover, setHover] = React.useState(false);
    const bg = active ? "#4bc3f1" : hover ? "rgba(75,195,241,0.25)" : "rgba(34,49,65,0.9)";
    return (
        <Tooltip tooltip={label}>
            <div
                onMouseEnter={() => setHover(true)} onMouseLeave={() => setHover(false)} onClick={onClick}
                style={{
                    width: "34rem", height: "34rem", display: "flex",
                    alignItems: "center", justifyContent: "center",
                    borderRadius: "12rem", cursor: "pointer",
                    backgroundColor: bg, border: "1rem solid rgba(75,195,241,0.35)",
                }}
            >
                <img src={icon} alt={label} style={{ width: "24rem", height: "24rem" }} />
            </div>
        </Tooltip>
    );
}

/* 「定位」：由 C# 把镜头和选中切到这种建筑的下一个已放置实例。
 * 定义在模块级，函数引用稳定——行组件是按引用比较属性的 */
function triggerLocate(i: number) {
    (window as any).engine.trigger("ssp.locate", i);
}

/* 定位按钮：贴在条目左上角，只有地图上放了这种建筑才显示。
 * 只是 一个图标，不带底框和边框（用户要求与 Find It 一致，带底框显得不好看）。
 * 自己画而不用原版 <Button variant="icon">：原版图标按钮在自绘面板里拿不到主题色，会渲染成近乎黑色（同关闭按钮）。
 * 图标直接引用原版的地图标记素材（和关闭按钮引用 Media/Glyphs/Close.svg 是同一种写法），不往包里复制图标。
 * 外面包一层 div 拦住点击冒泡，否则会连带触发条目的「进入放置」；title 置空是不让条目自带的名称提示盖住这里的功能提示 */
function LocateButton(props: { hint: string; selected?: boolean; onClick: () => void }) {
    const [hover, setHover] = React.useState(false);
    return (
        <Tooltip tooltip={props.hint}>
            <div
                title=""
                onClick={(e) => { e.stopPropagation(); props.onClick(); }}
                onMouseEnter={() => setHover(true)} onMouseLeave={() => setHover(false)}
                style={{
                    position: "absolute", top: "3rem", left: "3rem", zIndex: 2,
                    width: "24rem", height: "24rem", display: "flex", alignItems: "center", justifyContent: "center",
                    cursor: "pointer",
                }}
            >
                {/* 图标是原版的蓝色地图标记：放在深色条目上直接用；条目被选中时底色也是蓝色，转成白色才看得清 */}
                <img
                    src="Media/Game/Icons/MapMarker.svg" alt="" draggable={false}
                    style={{
                        width: "18rem", height: "18rem",
                        filter: props.selected ? "brightness(0) invert(1)" : hover ? "brightness(1.5)" : "none",
                        opacity: hover ? 1 : 0.95,
                    }}
                />
            </div>
        </Tooltip>
    );
}

/* 行组件：memo 化，避免筛选/翻页时重渲染所有已有条目 */
const ResultRow = React.memo(function ResultRow(props: {
    item: CatalogItem; ailIcon?: string; selected?: boolean; onPick: (i: number) => void;
    placed?: number; hint: string; onLocate: (i: number) => void;
}) {
    const { item, ailIcon, selected, onPick, placed, hint, onLocate } = props;
    const [hover, setHover] = React.useState(false);
    // 有 AIL 加载成功图就显示；否则始终用本模组打包的分区图，零硬依赖。
    const candidates = React.useMemo(
        () => ailIcon ? [ailIcon, iconForZone(item.z)] : [iconForZone(item.z)],
        [ailIcon, item.z]
    );
    const [idx, setIdx] = React.useState(0);
    React.useEffect(() => { setIdx(0); }, [candidates]);
    const iconSrc = candidates[Math.min(idx, candidates.length - 1)];
    return (
        <div
            title={item.n}
            onMouseEnter={() => setHover(true)} onMouseLeave={() => setHover(false)}
            onClick={() => onPick(item.i)}
            style={{
                position: "relative", // 定位按钮贴在条目左上角
                display: "flex", flexDirection: "column", alignItems: "center", justifyContent: "flex-start",
                width: "100%", height: "100%", boxSizing: "border-box",
                padding: "6rem", borderRadius: "4rem", cursor: "pointer",
                // 选中 = 与筛选 Chip 同款蓝色实底（#4bc3f1）；未选中仅悬停微亮
                backgroundColor: selected ? "#4bc3f1" : hover ? "rgba(75,195,241,0.18)" : "rgba(34,49,65,0.9)",
            }}
        >
            {placed ? <LocateButton hint={hint} selected={!!selected} onClick={() => onLocate(item.i)} /> : null}
            <img
                src={iconSrc}
                onError={() => {
                    if (idx < candidates.length - 1) {
                        console.error("[SSP] icon load failed: " + iconSrc);
                        setIdx(idx + 1);
                    }
                }}
                style={{ width: "84rem", height: "84rem", objectFit: "contain" }}
            />
            <div style={{
                marginTop: "4rem", width: "100%", height: "28rem",
                color: selected ? "#141b22" : "#f0fbff", fontSize: "10rem",
                textAlign: "center", lineHeight: "14rem",
                display: "-webkit-box", WebkitBoxOrient: "vertical", WebkitLineClamp: 2,
                overflow: "hidden", wordBreak: "break-word",
            }}>{item.n}</div>
            {item.si && (
                <div style={{
                    marginTop: "2rem",
                    color: selected ? "rgba(20,27,34,0.75)" : "#7d9bb5",
                    fontSize: "9rem", whiteSpace: "nowrap",
                }}>
                    {/* 标志性建筑（等级恒 5）与服务建筑（等级恒 0）不显示等级，只显示尺寸 */}
                    {(item.d === "Signature" || SERVICE_ZONES.includes(item.z))
                        ? `${item.w}x${item.dp}` : `L${item.l}　${item.w}x${item.dp}`}
                </div>
            )}
        </div>
    );
}, (a, b) => a.item.i === b.item.i && a.item.z === b.item.z && a.item.n === b.item.n
    && a.item.d === b.item.d && a.item.l === b.item.l && a.item.w === b.item.w
    && a.item.dp === b.item.dp && a.item.si === b.item.si
    && a.ailIcon === b.ailIcon && a.selected === b.selected && a.onPick === b.onPick
    // placed 决定定位按钮显不显示、hint 是它的提示文字：漏比较的话统计更新后按钮不会刷新
    && a.placed === b.placed && a.hint === b.hint && a.onLocate === b.onLocate);

/* ---------- 面板主体 ---------- */
function PanelBody(props: {
    onPick: (i: number) => void;
    onClose: () => void;
    selected: number;
    showFilter: boolean;
    onToggleFilter: () => void;
    filter: FilterState;
    onFilterChange: (next: FilterState) => void;
}) {
    const TextInput = useVanillaTextInput();
    const L = useText(); // 本地化：走游戏本地化字典
    const filter = props.filter;
    // 目录由 C# 一次性推送；重开面板直接用模块级缓存，零等待、无请求
    const [items, setItems] = React.useState<CatalogItem[]>(persisted.items);
    const [total, setTotal] = React.useState(persisted.total);
    const [complete, setComplete] = React.useState(persisted.complete);
    const [query, setQuery] = React.useState(persisted.query);
    // 单行 / 双行布局：初值来自 C# 保存的设置（随目录一起带过来，每个游戏进程只取一次，见目录更新处），
    // 之后以界面自己记的值为准；这里缓存只为重开面板零等待
    const [compact, setCompact] = React.useState(persisted.compact);
    const visibleRows = compact ? 1 : DEFAULT_ROWS;
    const viewH = visibleRows * ROW_H;
    const setLayout = (next: boolean) => {
        setCompact(next);
        persisted.compact = next;
        persisted.compactKnown = true; // 玩家已经定了，之后不再被目录里带的值覆盖
        (window as any).engine.trigger("ssp.setCompactLayout", next); // C# 写入用户设置并保存
    };
    // 每种建筑已放置了多少：初值用上次缓存的结果，重开面板时按钮不闪
    const [placed, setPlaced] = React.useState<Record<number, number>>(persisted.placed);

    React.useEffect(() => {
        const engine = (window as any).engine;
        let timer: any = null;
        const stop = () => { if (timer) { clearInterval(timer); timer = null; } };

        const onUpdate = (payload: string) => {
            try {
                const data: CatalogPayload = JSON.parse(payload);
                const list = (data?.items ?? []).map(toItem);
                const done = !!data?.complete;
                setItems(list);
                setTotal(data?.total ?? list.length);
                setComplete(done);
                persisted.items = list;
                persisted.total = data?.total ?? list.length;
                persisted.complete = done;
                // 布局偏好的初值随目录一起带过来，每个游戏进程只取这一次，之后以界面自己记的值为准。
                // 不能每次都取：值绑定在订阅时发回的是它上次推送时缓存的旧数据，并不会让 C# 重新取值
                // （反编译 GetterValueBinding 证实）。目录建完就不再变，重放旧值无妨；但布局切换之后
                // 缓存里还是旧值，每次都取的话重开面板就会被拨回双行。
                if (!persisted.compactKnown && typeof data?.compact === "boolean") {
                    persisted.compact = data.compact;
                    persisted.compactKnown = true;
                    setCompact(data.compact);
                }
                if (done) stop();
            } catch (e) {
                console.error("[SSP] catalog parse failed: " + e);
            }
        };

        engine.on("ssp.catalog.update", onUpdate);
        engine.trigger("ssp.catalog.subscribe");
        // 目录已构建完成并缓存过 → 订阅一次即拿到 complete=true，无需轮询；
        // 仍在构建（约 4 秒）才每 400ms 重新订阅，直到拿到 complete=true 为止
        if (!persisted.complete) {
            timer = setInterval(() => {
                if (persisted.complete) { stop(); return; }
                engine.trigger("ssp.catalog.subscribe");
            }, 400);
        }

        return () => { stop(); engine.off("ssp.catalog.update", onUpdate); };
    }, []);

    // 定位按钮的依据：C# 统计「每种建筑已放置了多少」后推送。订阅拿到的先是它上一次统计的缓存值（可能过时），
    // 面板打开时 C# 会重新统计并再推一次（之后每分钟一次、放置结束补一次），所以按钮很快会按实际情况修正
    React.useEffect(() => {
        const engine = (window as any).engine;
        const onUpdate = (payload: string) => {
            try {
                // 载荷是 JSON：[[目录下标, 数量], …]，只列有已放置建筑的条目
                const pairs = JSON.parse(payload) as [number, number][];
                const next: Record<number, number> = {};
                for (const pair of pairs) {
                    if (Array.isArray(pair)) {
                        next[pair[0]] = pair[1];
                    }
                }
                setPlaced(next);
                persisted.placed = next;
            } catch (e) {
                console.error("[SSP] placed parse failed: " + e);
            }
        };
        engine.on("ssp.placed.update", onUpdate);
        engine.trigger("ssp.placed.subscribe");
        return () => { engine.off("ssp.placed.update", onUpdate); };
    }, []);

    // Esc（工具取消）时由 C# 推事件关闭面板
    React.useEffect(() => {
        const onUIEvent = (payload: any) => {
            const ev = typeof payload === "string" ? payload : (payload?.value ?? "");
            if (ev === "closePanel" && props.onClose) {
                props.onClose();
            }
        };
        const engine = (window as any).engine;
        engine.on("ssp.uievent.update", onUIEvent);
        engine.trigger("ssp.uievent.subscribe");
        // 上报面板可见性：关闭后 C# 侧不再推送 uievent（避免 "no handler" 告警）
        engine.trigger("ssp.panelVisible", true);
        return () => {
            engine.trigger("ssp.panelVisible", false);
            engine.off("ssp.uievent.update", onUIEvent);
        };
    }, [props.onClose]);

    // Esc = 游戏的 Back 输入动作（不是 DOM keydown，Gameface 不会把按键派发给页面）。
    // 与 Find It 同款：用 InputActionConsumer 认领 Back，顺便阻止 Back 打开暂停菜单。
    // 两段式：放置激活中 → 第一次 Esc 只取消放置（面板保持），未在放置 → 关闭面板。
    const [toolActive, setToolActive] = React.useState(false);
    React.useEffect(() => {
        const engine = (window as any).engine;
        const onUpdate = (payload: any) => {
            const v = typeof payload === "boolean" ? payload : payload?.value;
            setToolActive(v === true);
        };
        engine.on("ssp.toolActive.update", onUpdate);
        engine.trigger("ssp.toolActive.subscribe");
        return () => { engine.off("ssp.toolActive.update", onUpdate); };
    }, []);
    const backActions = React.useMemo(
        () => ({
            Back: () => {
                if (toolActive) {
                    // 第一段 Esc：仅取消放置工具，面板保持打开
                    try {
                        (window as any).engine?.trigger?.("ssp.closeTool");
                    } catch { /* ignore */ }
                    return;
                }
                props.onClose?.();
            },
        }),
        [props.onClose, toolActive]
    );

    // 搜索纯前端：整份目录已在内存里，打字即时过滤，不触发任何 C# 调用
    const onChange = (q: string) => {
        setQuery(q);
        persisted.query = q;
    };

    // 搜索框用紧凑尺寸：它和「匹配 N / 共 M 个建筑」那行小字排在同一行，高度要协调，文字又必须完整可见
    const inputEl = TextInput ? (
        <TextInput value={query} onChange={onChange} placeholder={L("Search")} style={SEARCH_INPUT_STYLE} />
    ) : (
        <input
            value={query}
            onChange={(e: any) => onChange(e.currentTarget.value)}
            placeholder={L("Search")}
            style={SEARCH_INPUT_STYLE}
        />
    );

    const filterActive = filter.z || filter.s || filter.d || filter.l || filter.w || filter.dp;
    // 页签/筛选纯前端过滤：不重新请求、不等待，切换即时生效
    const needle = query.trim().toLowerCase();
    const visible = React.useMemo(
        () => items.filter((it) => matchesFilter(it, filter, needle)),
        [items, filter, needle]);

    // ★ 窗口化渲染（Find It 同款）：DOM 里永远只有可见的 1–2 行 + 1 行缓冲
    const rows = React.useMemo(() => chunk(visible, COLS), [visible]);
    const totalRows = rows.length;
    const maxScroll = Math.max(0, totalRows - visibleRows);
    const [scrollIndex, setScrollIndex] = React.useState(0);
    // 页签/筛选/搜索变化 → 回到顶部
    React.useEffect(() => { setScrollIndex(0); }, [filter.z, filter.s, filter.d, filter.l, filter.w, filter.dp, query]);
    React.useEffect(() => {
        if (scrollIndex > maxScroll) setScrollIndex(maxScroll);
    }, [maxScroll]);

    const firstRow = Math.max(0, Math.min(Math.floor(scrollIndex), maxScroll));
    const windowRows = rows.slice(firstRow, firstRow + visibleRows + 1);
    // 只把窗口内条目交给 AIL 调度；key 用原建筑名，换存档/换页都不会错图或重加载
    const visibleTargets = rows
        .slice(firstRow, firstRow + visibleRows)
        .flat()
        .map((it) => ({ i: it.i, key: it.rn }));
    const bufferTargets = rows
        .slice(firstRow + visibleRows, firstRow + visibleRows + 1)
        .flat()
        .map((it) => ({ i: it.i, key: it.rn }));
    const ailIcons = useOptionalAilIcons(visibleTargets, bufferTargets);
    const offsetY = -(scrollIndex - firstRow) * ROW_H;

    const scroll = (deltaRows: number) => {
        setScrollIndex((s) => Math.max(0, Math.min(maxScroll, s + deltaRows)));
    };

    // 自绘滚动条（Gameface 里原生滚动条不可控，Find It 也是自绘）
    // 滑块高度 = 轨道高度 × 可见行数 / 总行数；总行数不超过可见行数时占满整条轨道
    const thumbH = totalRows <= visibleRows
        ? viewH
        : Math.max(28, Math.round((viewH * visibleRows) / totalRows));
    const trackSpace = Math.max(1, viewH - thumbH);
    const thumbTop = maxScroll <= 0 ? 0 : Math.round((scrollIndex / maxScroll) * trackSpace);
    const trackRef = React.useRef<any>(null);

    // 拖拽：rect 只在按下时取一次（每次 mousemove 都 getBoundingClientRect 会强制布局 → 卡顿根源）
    const dragRef = React.useRef<{ y0: number; s0: number; travelPx: number } | null>(null);
    const [dragging, setDragging] = React.useState(false);
    const wasDragRef = React.useRef(false);

    const onThumbDown = (e: any) => {
        const rect = trackRef.current?.getBoundingClientRect();
        if (!rect) return;
        const scale = rect.height / viewH || 1; // rem → px
        dragRef.current = {
            y0: e.clientY,
            s0: scrollIndex,
            travelPx: Math.max(1, (trackSpace - thumbH) * scale),
        };
        wasDragRef.current = false;
        setDragging(true);
        e.stopPropagation?.();
        e.preventDefault?.();
    };

    const onDragMove = (e: any) => {
        const d = dragRef.current;
        if (!d) return;
        const next = Math.max(0, Math.min(maxScroll, Math.round(d.s0 + ((e.clientY - d.y0) * maxScroll) / d.travelPx)));
        if (next !== scrollIndex) {
            wasDragRef.current = true;
            setScrollIndex(next);
        }
    };

    const endDrag = () => {
        dragRef.current = null;
        setDragging(false);
    };

    return (
        /* 自绘面板容器（不用 cs2/ui Panel：它会给内容套一层滚动 → 双滚动条） */
        <div style={{
            width: `${PANEL_W}rem`, display: "flex", flexDirection: "column",
            borderRadius: "4rem", overflow: "hidden",
            backgroundColor: PANEL_BG,
            backdropFilter: "none",
            color: "#f0fbff", pointerEvents: "auto",
        }}>
            <InputActionConsumer actions={backActions} ignoreFocusState={true} />
            <div style={{
                display: "flex", alignItems: "center", justifyContent: "space-between",
                padding: "8rem 12rem", backgroundColor: "rgba(19,25,36,0.95)",
            }}>
                {/* 操作提示挂在标题上：鼠标悬停标题时显示（面板里不再单独占一行） */}
                <Tooltip tooltip={L("Hint")}>
                    <span style={{ fontSize: "14rem", fontWeight: 600, color: "#4bc3f1" }}>{L("Title")}</span>
                </Tooltip>
                <PanelClose onClose={props.onClose} />
            </div>
            <div style={{ display: "flex", flexDirection: "column", gap: "8rem", padding: "10rem" }}>
                {/* 类型页签（图标形式：原版分区/服务图标，悬停 Tooltip 显示原名）+ 同一行右端的筛选按钮。
                    搜索框在下面「匹配…」那一行的右端（用户定的布局） */}
                <div style={{ display: "flex", gap: "8rem", alignItems: "center" }}>
                    <div style={{ display: "flex", gap: "6rem", flexWrap: "wrap", flex: 1, minWidth: 0 }}>
                        {ZONE_TABS.map((t) => (
                            <IconTab key={t.key} icon={t.icon} label={L(t.labelKey)} active={filter.z === t.key}
                                onClick={() => props.onFilterChange({ ...filter, z: t.key })} />
                        ))}
                    </div>
                    <Chip label={filterActive ? L("FiltersActive") : L("Filters")} active={props.showFilter}
                        onClick={props.onToggleFilter} />
                </div>

                {/* 左：「搜索」标签 + 搜索框——标签的左边缘与上方第一个页签图标对齐，搜索框跟在标签右边（相对位置不变）；
                    右：「匹配 N / 共 M 个建筑」（右边缘与上方筛选按钮对齐）。用户定的布局。
                    靠右必须用整行的「两端对齐」来实现：Gameface 不支持用自动外边距把子项推到一侧（实测）。
                    用文字标签而不是放大镜图标：游戏的图标库里没有搜索图标，原版搜索框也只靠占位文字提示 */}
                <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: "12rem" }}>
                    <div style={{ display: "flex", alignItems: "center", gap: "8rem", flex: "0 0 auto" }}>
                        <span style={{ color: "#f0fbff", fontSize: "var(--fontSizeS)", whiteSpace: "nowrap" }}>{L("SearchShort")}</span>
                        <div style={{ width: `${SEARCH_W}rem`, flex: "0 0 auto" }}>{inputEl}</div>
                    </div>
                    <div style={{ color: "#7d9bb5", fontSize: "11rem", flex: "0 0 auto", whiteSpace: "nowrap" }}>
                        {complete
                            ? L("Matched", visible.length, items.length)
                            : L("Catalog", total)}
                    </div>
                </div>

                <div style={{ display: "flex", gap: "6rem", width: "100%" }}>
                    <div
                        onWheel={(e: any) => { scroll((e?.deltaY ?? 0) > 0 ? 1 : -1); e.stopPropagation?.(); }}
                        style={{ height: `${viewH}rem`, width: `${GRID_W}rem`, overflow: "hidden", position: "relative" }}
                    >
                        <div style={{ position: "absolute", left: 0, right: 0, top: `${offsetY}rem` }}>
                            {windowRows.map((row, ri) => (
                                <div key={ri} style={{ display: "flex", gap: `${GAP}rem`, height: `${ROW_H - GAP}rem`, marginBottom: `${GAP}rem` }}>
                                    {row.map((it) => (
                                        <div key={it.i} style={{ width: `${TILE_W}rem`, flex: "0 0 auto" }}>
                                            <ResultRow item={it} ailIcon={ailIcons.get(it.i)}
                                                selected={props.selected === it.i}
                                                placed={placed[it.i]}
                                                hint={L("LocateHint", placed[it.i] ?? 0)}
                                                onPick={props.onPick} onLocate={triggerLocate} />
                                        </div>
                                    ))}
                                </div>
                            ))}
                        </div>
                    </div>

                    {/* 滚动条 */}
                    <div
                        ref={trackRef}
                        onClick={(e: any) => {
                            if (wasDragRef.current) return; // 拖完松手不触发点击跳页
                            const rect = trackRef.current?.getBoundingClientRect();
                            if (!rect) return;
                            scroll(e.clientY < rect.y + thumbTop ? -visibleRows : visibleRows);
                        }}
                        style={{
                            width: "8rem", height: `${viewH}rem`, borderRadius: "4rem",
                            backgroundColor: "rgba(240,251,255,0.10)", position: "relative", flex: "0 0 auto",
                        }}
                    >
                        <div
                            onMouseDown={onThumbDown}
                            style={{
                                position: "absolute", left: 0, right: 0, top: `${thumbTop}rem`, height: `${thumbH}rem`,
                                borderRadius: "4rem", backgroundColor: "rgba(75,195,241,0.75)", cursor: "pointer",
                            }}
                        />
                    </div>
                    {dragging && (
                        <div
                            onMouseMove={onDragMove}
                            onMouseUp={endDrag}
                            onMouseLeave={endDrag}
                            style={{ position: "fixed", left: 0, top: 0, right: 0, bottom: 0, zIndex: 50, cursor: "ns-resize" }}
                        />
                    )}
                </div>

                {/* 左：翻页提示；右：单行 / 双行开关，悬停有说明。
                    操作提示不在这里单独占一行（面板要尽量矮）：悬停面板标题时以 tooltip 显示，见标题栏 */}
                <div style={{ display: "flex", alignItems: "center", justifyContent: "space-between", gap: "12rem" }}>
                    <div style={{ color: "#7d9bb5", fontSize: "10rem", flex: 1, minWidth: 0 }}>
                        {L("Rows", Math.min(totalRows, firstRow + 1), Math.min(totalRows, firstRow + visibleRows), totalRows)}
                    </div>
                    <Tooltip tooltip={L("LayoutNote")}>
                        <div style={{ flex: "0 0 auto" }}>
                            <LayoutSwitch checked={compact} trueText={L("LayoutOneRow")} falseText={L("LayoutTwoRows")} onChange={setLayout} />
                        </div>
                    </Tooltip>
                </div>
            </div>
        </div>
    );
}

function chunk<T>(arr: T[], count: number): T[][] {
    const rows: T[][] = [];
    for (let i = 0; i < arr.length; i += count) {
        rows.push(arr.slice(i, i + count));
    }
    return rows;
}

/* ---------- 独立筛选面板（与主面板并排，不遮挡不裁剪；由外层容器定位） ---------- */
function FilterPanel(props: { filter: FilterState; apply: (next: FilterState) => void; onClose: () => void }) {
    const { filter, apply } = props;
    const L = useText();
    // 密度/等级两行仅分区页签下显示；风格行更窄（仅住宅/混合/商业，办公/工业无风格区分）；面宽/进深恒显示
    const zoned = zonedFilterActive(filter.z);
    const styleRow = STYLE_TABS.includes(filter.z);
    return (
        <Panel header={L("FilterTitle")} onClose={props.onClose} style={{ width: "470rem" }}>
            <div style={{ display: "flex", flexDirection: "column", gap: "6rem", padding: "10rem" }}>
                {styleRow && (
                <div style={{ display: "flex", gap: "6rem", alignItems: "center" }}>
                    <span style={{ color: "#7d9bb5", fontSize: "11rem", width: "52rem" }}>{L("Style")}</span>
                    {STYLE_OPTS.map((s) => (
                        <Chip key={s.key} label={L(s.labelKey)} active={filter.s === s.key}
                            onClick={() => apply({ ...filter, s: s.key })} />
                    ))}
                </div>
                )}
                {zoned && (
                <div style={{ display: "flex", gap: "6rem", alignItems: "center" }}>
                    <span style={{ color: "#7d9bb5", fontSize: "11rem", width: "52rem" }}>{L("Density")}</span>
                    {DENSITY_OPTS.map((d) => (
                        <Chip key={d} label={DENSITY_LABEL(L)[d]} active={filter.d === d}
                            onClick={() => apply({ ...filter, d })} />
                    ))}
                </div>
                )}
                {zoned && (
                <div style={{ display: "flex", gap: "6rem", alignItems: "center" }}>
                    {/* 悬停「等级」标签说明为何只有 1/3/5（原版 2/4 级外观与 1/3 相同，目录侧已裁剪） */}
                    <Tooltip tooltip={L("LevelNote")}>
                        <span style={{ color: "#7d9bb5", fontSize: "11rem", width: "52rem", cursor: "help" }}>{L("Level")}</span>
                    </Tooltip>
                    {LEVEL_OPTS.map((l) => (
                        <Chip key={l} label={l === 0 ? L("All") : `L${l}`} active={filter.l === l}
                            onClick={() => apply({ ...filter, l })} />
                    ))}
                </div>
                )}
                <div style={{ display: "flex", gap: "6rem", alignItems: "center" }}>
                    <span style={{ color: "#7d9bb5", fontSize: "11rem", width: "52rem" }}>{L("Width")}</span>
                    {SIZE_OPTS.map((w) => (
                        <Chip key={w} label={w === 0 ? L("All") : w === GT_SIZE ? ">6" : String(w)} active={filter.w === w}
                            onClick={() => apply({ ...filter, w })} />
                    ))}
                </div>
                <div style={{ display: "flex", gap: "6rem", alignItems: "center" }}>
                    <span style={{ color: "#7d9bb5", fontSize: "11rem", width: "52rem" }}>{L("Depth")}</span>
                    {SIZE_OPTS.map((dp) => (
                        <Chip key={dp} label={dp === 0 ? L("All") : dp === GT_SIZE ? ">6" : String(dp)} active={filter.dp === dp}
                            onClick={() => apply({ ...filter, dp })} />
                    ))}
                </div>
                <div style={{ color: "#7d9bb5", fontSize: "10rem" }}>{L("FilterNote")}</div>
            </div>
        </Panel>
    );
}

/* ---------- 主容器：工具栏按钮 + 主面板 + 筛选面板 ---------- */
// 下面两个是原版工具栏的样式类（按钮外形、分隔线），从游戏的界面模块里按路径取出来复用
const ToolBarButtonTheme: Theme | any = getModule(
    "game-ui/game/components/toolbar/components/feature-button/toolbar-feature-button-new.module.scss",
    "classes"
);
const ToolBarTheme: Theme | any = getModule("game-ui/game/components/toolbar/toolbar.module.scss", "classes");

/**
 * 本模组在工具栏上的入口，也是整个面板的宿主。
 *
 * 这是游戏提供的一种「包装原版组件」的写法：index.tsx 里把它登记为对原版
 * PhotoModeToggle 按钮的扩展，游戏就会把【原版的那个按钮组件】作为参数 Component 传进来。
 * 这里返回的新组件要做两件事：画出我们自己的按钮，然后把传进来的原版组件
 * （<Component {...otherProps} />）原样渲染出来——少了这一句，原版那个按钮就消失了。
 *
 * 面板开关、筛选面板开关、选中条目这些状态放在这个宿主组件里，而不是放在面板组件里：
 * 面板关闭时只是不再渲染面板（下面 open 为假时整块不渲染），宿主组件本身还在，
 * 所以重新打开面板时这些状态仍然保留。
 *
 * 与模块级状态的分工：整份目录缓存、搜索词、筛选条件放在模块级的 persisted 里，
 * 面板的挂载与卸载不会动它们；上面这几个开关和选中项则跟着宿主组件走。
 */
export const SSPToolbarIcon: ModuleRegistryExtend = (Component) => {
    return (props: any) => {
        // children 不属于这个宿主；其余的 props 要原样交给被包装的原版组件
        const { children, ...otherProps } = props || {};
        // open：主面板是否打开。showFilter 单独记，这样关掉主面板不会连带忘掉「筛选面板是开着的」
        const [open, setOpen] = React.useState(false);
        const [showFilter, setShowFilter] = React.useState(false);
        // 当前选中条目（最近一次点击放置的）：蓝色高亮显示；面板关闭重开仍保留
        const [selected, setSelected] = React.useState(-1);
        // 筛选状态提到这里：面板与筛选弹层共用同一份 state，点选即刻高亮
        const [filter, setFilter] = React.useState<FilterState>(persisted.filter);
        // 点击条目 = 选中并通知 C# 激活放置工具（"ssp.select" 对应 SceneryPloppableUISystem.Select）
        const pick = React.useCallback((i: number) => {
            setSelected(i);
            (window as any).engine.trigger("ssp.select", i);
            // 保持面板打开（Find It 同款），可继续换选/连放
        }, []);
        const applyFilter = React.useCallback((next: FilterState) => {
            // 纯前端过滤：只改本地状态，不触发任何 C# 请求（缓存与列表都不动）
            persisted.filter = next;
            setFilter(next);
        }, []);
        // 关闭主面板时保留筛选面板的展开状态（showFilter 在本组件，工具栏不卸载 → 状态天然存活），
        // 下次打开面板时筛选面板按关闭前的状态恢复；筛选条件本身经 persisted.filter 持久化。
        const closeAll = React.useCallback(() => { setOpen(false); }, []);
        return (
            <>
                <Button
                    src={sspIcon}
                    className={classNames(ToolBarButtonTheme?.button, open && ToolBarButtonTheme?.selected)}
                    variant="icon"
                    selected={open}
                    onSelect={() => setOpen(!open)}
                />
                <div className={ToolBarTheme?.divider}></div>
                <Component {...otherProps}></Component>
                {open && (
                    <Portal>
                        {/* Find It 同款：水平居中、贴着工具栏上方；pointer-events 只开在面板上 */}
                        <div style={{
                            position: "absolute",
                            left: 0, right: 0,
                            bottom: "calc(2 * var(--toolbarHeight))",
                            display: "flex", justifyContent: "center",
                            pointerEvents: "none",
                        }}>
                            <div style={{ position: "relative", pointerEvents: "auto" }}>
                                <ErrorBoundary>
                                    <PanelBody
                                        onPick={pick}
                                        onClose={closeAll}
                                        selected={selected}
                                        showFilter={showFilter}
                                        onToggleFilter={() => setShowFilter((s) => !s)}
                                        filter={filter}
                                        onFilterChange={applyFilter}
                                    />
                                </ErrorBoundary>
                                {showFilter && (
                                    <div style={{ position: "absolute", left: `${PANEL_W + 16}rem`, bottom: 0 }}>
                                        <FilterPanel
                                            filter={filter}
                                            apply={applyFilter}
                                            onClose={() => setShowFilter(false)}
                                        />
                                    </div>
                                )}
                            </div>
                        </div>
                    </Portal>
                )}
            </>
        );
    };
}
