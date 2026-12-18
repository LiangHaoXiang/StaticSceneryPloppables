# -*- coding: utf-8 -*-
"""生成《架构总览》（docs/架构总览.md）里的四张图。

用法（需要 Pillow）：
    python docs/diagrams/draw_architecture.py

会在本目录下覆盖写入 01~04 开头的四个 PNG。模组结构变了以后，改这里的文字和布局再重新运行。
图是按两倍尺寸绘制后缩小的，这样缩放查看时文字仍然清晰。
"""
import math
import os

from PIL import Image, ImageDraw, ImageFont

S = 2                                   # 超采样倍数
HERE = os.path.dirname(os.path.abspath(__file__))
FONT = r"C:\Windows\Fonts\msyh.ttc"     # 微软雅黑
FONT_BOLD = r"C:\Windows\Fonts\msyhbd.ttc"

# 配色：C# 一侧蓝色，界面一侧紫色，游戏本体灰色；绿 / 黄 / 灰表示保留 / 过滤 / 不复制
BG, TEXT, MUTED, LINE = "#ffffff", "#1f2933", "#52606d", "#cbd5e0"
CS, CS_B = "#eaf2fc", "#2b6cb0"
UI, UI_B = "#f3eefc", "#6b46c1"
ENG, ENG_B = "#f4f6f8", "#718096"
OK, OK_B = "#e6f6ec", "#2f855a"
FLT, FLT_B = "#fffaf0", "#b7791f"
DROP, DROP_B = "#f7fafc", "#8a94a6"
TO_CS = "#c05621"                       # 界面 -> C#
TO_UI = "#2b6cb0"                       # C# -> 界面

_fonts = {}


def font(size, bold=False):
    key = (size, bold)
    if key not in _fonts:
        _fonts[key] = ImageFont.truetype(FONT_BOLD if bold else FONT, int(round(size * S)))
    return _fonts[key]


def units(s):
    """把字符串切成换行单位：连续的英文 / 数字算一个整体，其它字符各算一个。"""
    out, buf = [], ""
    for ch in s:
        if ch.isascii() and not ch.isspace():
            buf += ch
        else:
            if buf:
                out.append(buf)
                buf = ""
            out.append(ch)
    if buf:
        out.append(buf)
    return out


class Canvas:
    def __init__(self, w):
        self.w, self.h = w, 4000
        self.im = Image.new("RGB", (w * S, self.h * S), BG)
        self.d = ImageDraw.Draw(self.im)

    def tw(self, s, size, bold=False):
        bb = self.d.textbbox((0, 0), s, font=font(size, bold))
        return (bb[2] - bb[0]) / S

    def wrap(self, s, maxw, size=13, bold=False):
        lines, cur = [], ""
        for u in units(s):
            if cur and self.tw(cur + u, size, bold) > maxw:
                lines.append(cur.rstrip())
                cur = u.lstrip()
            else:
                cur += u
        if cur:
            lines.append(cur.rstrip())
        return lines

    def text(self, x, y, s, size=13, fill=TEXT, bold=False, anchor="la"):
        self.d.text((x * S, y * S), s, font=font(size, bold), fill=fill, anchor=anchor)

    def box(self, x, y, w, h, fill, outline, r=10, width=2):
        self.d.rounded_rectangle([x * S, y * S, (x + w) * S, (y + h) * S],
                                 radius=r * S, fill=fill, outline=outline, width=max(1, int(width * S)))

    def line(self, pts, fill, width=2):
        self.d.line([(x * S, y * S) for x, y in pts], fill=fill, width=max(1, int(width * S)), joint="curve")

    def dashed(self, x1, y1, x2, y2, fill=LINE, width=1.5, dash=7, gap=5):
        if x1 == x2:
            y = y1
            while y < y2:
                e = min(y + dash, y2)
                self.line([(x1, y), (x1, e)], fill, width)
                y = e + gap
        else:
            x = x1
            while x < x2:
                e = min(x + dash, x2)
                self.line([(x, y1), (e, y1)], fill, width)
                x = e + gap

    def head(self, x_from, y_from, x_to, y_to, fill, size=11):
        a = math.atan2(y_to - y_from, x_to - x_from)
        p1 = (x_to - size * math.cos(a - 0.45), y_to - size * math.sin(a - 0.45))
        p2 = (x_to - size * math.cos(a + 0.45), y_to - size * math.sin(a + 0.45))
        self.d.polygon([(x * S, y * S) for x, y in ((x_to, y_to), p1, p2)], fill=fill)

    def arrow(self, x1, y1, x2, y2, fill=MUTED, width=2, size=11):
        self.line([(x1, y1), (x2, y2)], fill, width)
        self.head(x1, y1, x2, y2, fill, size)

    def poly_arrow(self, pts, fill=MUTED, width=2, size=11):
        self.line(pts, fill, width)
        self.head(pts[-2][0], pts[-2][1], pts[-1][0], pts[-1][1], fill, size)

    def node(self, x, y, w, title, body=None, fill=ENG, outline=ENG_B, pad=14,
             tsize=15, bsize=12, align="center", min_h=0, body_fill=MUTED):
        """带标题和说明文字的圆角框，文字自动换行并垂直居中。返回框的下边缘。"""
        paras = body if isinstance(body, list) else ([body] if body else [])
        lines = [l for p in paras for l in self.wrap(p, w - 2 * pad, bsize)]
        th, lh = 23, 19
        block = (th if title else 0) + lh * len(lines)
        h = max(min_h, pad + block + pad - 6)
        self.box(x, y, w, h, fill, outline)
        cy = y + (h - block) / 2
        if title:
            if align == "center":
                self.text(x + w / 2, cy, title, tsize, outline, True, anchor="ma")
            else:
                self.text(x + pad, cy, title, tsize, TEXT, True)
            cy += th
        for l in lines:
            if align == "center":
                self.text(x + w / 2, cy, l, bsize, body_fill, anchor="ma")
            else:
                self.text(x + pad, cy, l, bsize, body_fill)
            cy += lh
        return y + h

    def pill(self, cx, cy, s, fill, color, size=12.5):
        w = self.tw(s, size, True) + 22
        self.box(cx - w / 2, cy - 14, w, 28, fill, color, r=14, width=1.5)
        self.text(cx, cy, s, size, color, True, anchor="mm")
        return w

    def save(self, name, bottom):
        out = self.im.crop((0, 0, self.w * S, int(bottom * S))).resize((self.w, int(bottom)), Image.LANCZOS)
        path = os.path.join(HERE, name)
        out.save(path, optimize=True)
        print("wrote", os.path.basename(path), out.size)


# ---------------------------------------------------------------- 图 1 文件地图
def fig_module_map():
    c = Canvas(1400)
    c.text(40, 26, "图 1　文件地图：C# 一侧、界面一侧，中间是 11 个绑定", 22, TEXT, True)
    c.text(40, 64, "两侧都运行在游戏进程里，彼此只通过这 11 个绑定通信", 13.5, MUTED)

    def panel(x, title, items, fill, outline, note=None):
        top, w, h = 104, 470, 660
        c.box(x, top, w, h, "#fcfdfe", outline, r=14)
        c.text(x + 18, top + 14, title, 16, outline, True)
        y = top + 52
        for name, role in items:
            y = c.node(x + 16, y, w - 32, name, role, fill, outline, pad=11, tsize=13.5, bsize=11.5,
                       align="left", min_h=62) + 12
        if note:
            for l in c.wrap(note, w - 36, 12):
                c.text(x + 18, y + 4, l, 12, MUTED)
                y += 19

    panel(40, "C#（在游戏的模拟线程里运行）", [
        ("Mod.cs", "入口：注册系统、界面词条、信息卡，读入用户设置"),
        ("GrowableVariantSystem.cs", "目录工厂：扫描原版建筑、生成克隆、排序"),
        ("SceneryPloppableUISystem.cs", "桥：推送目录，转发界面发来的动作"),
        ("SceneryPloppableUISystem.Locate.cs", "定位：统计每种建筑已放置多少，响应定位点击"),
        ("Tools/SceneryPlacementTool.cs", "放置工具：把克隆交给原版创建管线"),
        ("SspModInfoSection.cs", "信息面板里的模组卡：决定显不显示"),
        ("SspSettings.cs", "用户设置：单行 / 双行布局，由游戏保存"),
        ("LocaleSSP.cs / PrefabNamePatcher.cs", "界面词条、建筑名称的本地化"),
    ], CS, CS_B)
    panel(890, "界面（游戏内嵌的网页界面，React）", [
        ("index.tsx", "入口：登记两处界面扩展"),
        ("ssp-panel.tsx", "工具栏按钮、建筑面板、筛选面板、定位按钮"),
        ("optional-ail-icons.ts", "条目图标：可选的 Asset Icon Library 支持"),
        ("ssp-info-section.tsx", "信息面板里的模组卡：借用原版渲染器"),
    ], UI, UI_B,
        note="界面被打包成一个 .mjs 文件，和 C# 的 dll 放在同一个模组目录里，游戏启动时一起加载。")

    mx, mw = 540, 320
    c.text(mx, 104, "11 个绑定", 16, TEXT, True)

    def tag(y, name, note, color):
        c.box(mx, y, mw, 46, "#ffffff", LINE, r=8, width=1.5)
        c.d.rounded_rectangle([mx * S, y * S, (mx + 7) * S, (y + 46) * S], radius=4 * S, fill=color)
        c.text(mx + 18, y + 7, name, 13, TEXT, True)
        c.text(mx + 18, y + 25, note, 11, MUTED)
        return y + 46 + 8

    c.text(mx, 138, "C# 推给界面：C# 更新绑定的值，界面收到事件", 11.5, MUTED)
    y = 160
    for name, note in [
        ("catalog", "目录；构建中分批推，建完推最终版"),
        ("uievent", "关面板（切到别的工具时）"),
        ("toolActive", "放置工具是否激活（Esc 判断用）"),
        ("optionalIconResult", "某一个条目的图标地址"),
        ("placed", "每种建筑已放置了多少"),
    ]:
        y = tag(y, name, note, TO_UI)
    c.text(mx, y + 12, "界面调 C#：界面发起触发，C# 执行动作", 11.5, MUTED)
    y += 34
    for name, note in [
        ("select", "点击条目：开始放置"),
        ("closeTool", "Esc 第一次按下：只退工具"),
        ("panelVisible", "面板打开或关闭"),
        ("requestOptionalIcon", "查可见条目的图标"),
        ("setCompactLayout", "切换面板单行 / 双行，并保存"),
        ("locate", "定位到下一个已放置的同类建筑"),
    ]:
        y = tag(y, name, note, TO_CS)

    # 中间那列（C# 推给界面 5 个 + 界面调 C# 6 个标签，底边约 792）比两侧的面板高；图例和底部说明框要排在它下面
    c.arrow(40, 828, 88, 828, TO_UI, 2.5)
    c.text(100, 820, "C# 里有新值时调用绑定的 Update()，界面收到「绑定名.update」事件", 12.5, TEXT)
    c.arrow(40, 856, 88, 856, TO_CS, 2.5)
    c.text(100, 848, "界面调用 engine.trigger(\"绑定名\", 参数)，C# 里对应的处理函数被执行", 12.5, TEXT)

    c.node(40, 886, 1320, None,
           "游戏本体提供基础：prefab 系统与各类 ECS 系统（C# 直接调用）；界面组件、模块注册表、本地化字典（界面通过 cs2/* 模块使用）",
           ENG, ENG_B, tsize=12.5, bsize=12.5, min_h=52)
    c.save("01-module-map.png", 966)


# ---------------------------------------------------------------- 图 2 启动时序
def fig_startup():
    c = Canvas(1400)
    c.text(40, 26, "图 2　启动时序：从游戏启动到面板可用", 22, TEXT, True)
    c.text(40, 64, "数字是全部 DLC 齐全时的实测值（目录 2435 栋）", 13.5, MUTED)
    w, gap = 290, 40
    xs = [40 + i * (w + gap) for i in range(4)]

    row1 = [
        ("游戏启动", ["模组被加载，", "入口 Mod.OnLoad 立刻执行"], ENG, ENG_B),
        ("Mod.OnLoad", ["注册三个系统和信息卡", "注册 11 种语言的界面词条", "（瞬间完成）"], CS, CS_B),
        ("进入城市", ["载入或新建存档之后，", "目录工厂才开始工作"], ENG, ENG_B),
        ("扫描", ["把所有建筑查一遍，", "挑出要收录的 2435 栋", "约 7 毫秒"], CS, CS_B),
    ]
    for i, (t, b, f, o) in enumerate(row1):
        c.node(xs[i], 104, w, t, b, f, o, min_h=130)
        if i < 3:
            c.arrow(xs[i] + w + 6, 169, xs[i + 1] - 6, 169, MUTED)

    c.poly_arrow([(xs[3] + w / 2, 234), (xs[3] + w / 2, 268), (xs[0] + w / 2, 268), (xs[0] + w / 2, 306)], MUTED)

    row2 = [
        ("分帧克隆", ["每帧最多处理 40 栋，", "做满 4 栋后用时一到约 3 毫秒就收工，", "不卡画面；一共 5.5～8 秒"], CS, CS_B),
        ("排序", ["按分区、密度、占地、等级等", "八级规则排好，只排一次"], CS, CS_B),
        ("补建筑名词条", ["2435 条「克隆名对应原版名」，", "切换语言时重做"], CS, CS_B),
        ("目录就绪", ["面板一订阅就能拿到整份目录；", "之后搜索、筛选都在界面里做"], UI, UI_B),
    ]
    for i, (t, b, f, o) in enumerate(row2):
        c.node(xs[i], 310, w, t, b, f, o, min_h=150)
        if i < 3:
            c.arrow(xs[i] + w + 6, 385, xs[i + 1] - 6, 385, MUTED)

    c.node(40, 486, 1320, None, "目录没建完时打开面板也不会出错：界面每 400 毫秒重新订阅一次，直到目录到齐。",
           "#fffaf0", FLT_B, tsize=12.5, bsize=12.5, min_h=48, body_fill=TEXT)
    c.save("02-startup-sequence.png", 562)


# ---------------------------------------------------------------- 图 3 克隆保留了什么
def fig_clone():
    c = Canvas(1400)
    c.text(40, 26, "图 3　从原版建筑到克隆：保留什么、去掉什么", 22, TEXT, True)
    c.text(40, 64, "目录里的每一栋，都是这样从原版建筑复制出来的", 13.5, MUTED)

    c.node(40, 96, 470, "原版建筑", "有自己的属性，参与城市模拟", ENG, ENG_B, min_h=64)
    c.arrow(520, 128, 640, 128, MUTED, 2.5)
    c.node(652, 96, 708, "克隆：SSP_S_〈原名〉",
           ["模型、地皮、装饰都和原版一样，", "但没有任何属性，不参与模拟"], OK, OK_B, min_h=64)

    cols = [(40, 430), (496, 170), (692, 668)]
    heads = ["原版建筑里的东西", "处理", "克隆里留下什么"]
    c.box(40, 186, 1320, 38, "#edf2f7", LINE, r=8, width=1.5)
    for (x, w), htxt in zip(cols, heads):
        c.text(x + w / 2, 186 + 19, htxt, 13, TEXT, True, anchor="mm")

    rows = [
        ("外观、尺寸等基础字段", "照拷", OK, OK_B, "和原版一模一样的模型与占地"),
        ("地皮声明（ObjectSubAreas）", "照拷", OK, OK_B, "放下时生成地皮表面"),
        ("随机装饰（SpawnableObject）", "照拷", OK, OK_B, "放下时由游戏抽签决定长哪些装饰"),
        ("子物体（ObjectSubObjects）", "过滤", FLT, FLT_B, "保留车位等；去掉站台、工作点、起飞点、信箱这类隐形标记"),
        ("附属线网（ObjectSubNets）", "过滤", FLT, FLT_B, "保留道路与人行道；去掉输电线、轨道、水管、水道"),
        ("图标、主题等界面信息（UIObject 等）", "照拷并脱离原版菜单", OK, OK_B, "有图标，但不会出现在原版的菜单和选楼列表里"),
        ("分区生长属性（SpawnableBuilding）、服务与地标属性、各类模拟数据", "不复制", DROP, DROP_B,
         "没有费用、员工、服务覆盖，也不产生经验"),
        ("资产来源与旧标识", "不带", DROP, DROP_B, "资产引用置空、旧标识不带走：克隆由本模组自己负责"),
    ]
    y = 232
    for left, status, fill, border, right in rows:
        l1 = c.wrap(left, cols[0][1] - 28, 13)
        l3 = c.wrap(right, cols[2][1] - 28, 13)
        h = max(48, 14 + 19 * max(len(l1), len(l3)))
        c.box(40, y, 1320, h, "#ffffff", LINE, r=8, width=1.5)
        cy = y + (h - 19 * len(l1)) / 2
        for l in l1:
            c.text(cols[0][0] + 14, cy, l, 13, TEXT)
            cy += 19
        c.pill(cols[1][0] + cols[1][1] / 2, y + h / 2, status, fill, border)
        cy = y + (h - 19 * len(l3)) / 2
        for l in l3:
            c.text(cols[2][0] + 14, cy, l, 13, TEXT)
            cy += 19
        y += h + 6

    c.node(40, y + 12, 1320, None, "一句话：放在城市里看起来和真建筑一样，但不产生费用、员工、服务覆盖和经验。",
           OK, OK_B, tsize=12.5, bsize=13, min_h=48, body_fill=TEXT)
    c.save("03-clone-whitelist.png", y + 82)


# ---------------------------------------------------------------- 图 4 放置时序
def fig_placement():
    # 名称、填充色、边框色、中线位置、标题框宽度
    lanes = [("玩家", ENG, ENG_B, 170, 170),
             ("面板（界面）", UI, UI_B, 520, 240),
             ("桥（C#）", CS, CS_B, 870, 200),
             ("放置工具与原版创建管线", OK, OK_B, 1215, 310)]
    P, U, B, T = 0, 1, 2, 3

    def run(c, lifeline_bottom):
        """把整张图画在 c 上。lifeline_bottom 为空表示这是「量高度」的第一遍，不画生命线。"""
        c.text(40, 20, "图 4　放置时序：点一下条目之后发生了什么", 22, TEXT, True)
        if lifeline_bottom is not None:
            # 生命线要先画，这样箭头和说明框才会盖在它上面
            for _, _, _, cx, _ in lanes:
                c.dashed(cx, 108, cx, lifeline_bottom - 6)
        for name, f, o, cx, w in lanes:
            c.box(cx - w / 2, 62, w, 46, f, o, r=10)
            c.text(cx, 62 + 23, name, 14, o, True, anchor="mm")

        y = [150]

        def msg(a, b, label, color=TEXT, dashed=False):
            x1, x2 = lanes[a][3], lanes[b][3]
            if dashed:
                c.dashed(min(x1, x2), y[0], max(x1, x2), y[0], color, 2, 9, 6)
                c.head(x1, y[0], x2, y[0], color)
            else:
                c.arrow(x1, y[0], x2, y[0], color, 2)
            tw = c.tw(label, 13)
            c.d.rectangle([(x1 + x2 - tw) / 2 * S - 4 * S, (y[0] - 25) * S,
                           (x1 + x2 + tw) / 2 * S + 4 * S, (y[0] - 3) * S], fill=BG)
            c.text((x1 + x2) / 2, y[0] - 24, label, 13, color, anchor="ma")
            y[0] += 46

        def note(lane, lines, fill=ENG, outline=ENG_B, width=300, body_fill=TEXT):
            """在某条生命线上放一个说明框，返回框的下边缘。"""
            cx = lanes[lane][3]
            return c.node(cx - width / 2, y[0], width, None, lines, fill, outline, pad=10, bsize=12, body_fill=body_fill)

        msg(P, U, "点击一个建筑")
        msg(U, B, "ssp.select（目录里的下标）", TO_CS)
        msg(B, T, "激活放置工具，指定这栋克隆（创建模式）")
        y[0] += 6
        y[0] = note(T, ["鼠标移动：按克隆显示预览，", "并做原版的放置校验", "（重叠、地形、道路连接等）"]) + 24
        msg(P, T, "左键放下")
        y[0] += 4
        b1 = note(T, ["原版创建管线按克隆的声明生成：", "地皮、子物体（车位等）、道路与人行道；", "随机装饰在这一刻一次性抽签"], OK, OK_B)
        b2 = note(U, ["面板保持打开，", "可以接着放下一栋"], UI, UI_B, width=220)
        y[0] = max(b1, b2) + 30

        c.dashed(40, y[0], 1360, y[0], LINE, 1.5)
        c.text(40, y[0] + 10, "结束放置的三种方式", 15, TEXT, True)
        y[0] += 46
        # 「切到别的工具」是游戏里的操作，直接让工具停用，面板并不参与（Esc 才由面板自己处理）。
        # 右键不在这里：放置时右键是旋转建筑，不会让工具停用
        msg(P, T, "切到别的工具")
        msg(T, B, "工具停用（桥在每帧更新时发现）", MUTED, dashed=True)
        msg(B, U, "ssp.uievent：关面板", TO_UI)
        y[0] += 2
        y[0] = note(U, ["面板关闭"], UI, UI_B, width=170) + 24
        msg(P, U, "Esc（第一次）")
        msg(U, B, "ssp.closeTool", TO_CS)
        y[0] += 2
        y[0] = note(B, ["只退工具，面板不关"], CS, CS_B, width=210) + 24
        msg(P, U, "Esc（第二次）")
        y[0] += 2
        y[0] = note(U, ["面板关闭"], UI, UI_B, width=170) + 30
        return y[0]

    bottom = run(Canvas(1400), None)      # 第一遍：只为量出总高度
    c = Canvas(1400)
    bottom = run(c, bottom)               # 第二遍：先画生命线，再画其余内容
    c.save("04-placement-sequence.png", bottom)


if __name__ == "__main__":
    fig_module_map()
    fig_startup()
    fig_clone()
    fig_placement()
