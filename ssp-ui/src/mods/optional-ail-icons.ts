import React from "react";

/**
 * 可选的 AIL 建筑图标（Asset Icon Library 是第三方模组，装没装都不影响本模组）。
 *
 * 做什么：面板只把「当前可见 + 一行缓冲」的条目交给这里，这里逐个向 C# 查询该建筑的图标地址，
 * 真正加载成功后才交给条目显示；查不到或加载失败就什么都不返回，条目继续用自带的分区图。
 *
 * 三条不变量（都对应过真实 bug，回归测试见 tests/optional-ail-icons.test.cjs）：
 *   1. 缓存按「原版建筑名」而不是目录下标——下标只是目录里的位置，历史上出过换档后下标指到别的建筑、图标张冠李戴的 bug；
 *   2. 缓存放在模块级——面板关闭重开、切换存档都不重新加载同一张图；
 *   3. 调度没有「总超时」——否则面板开满 90 秒后，新滚出来的条目永远拿不到图标。
 *
 * C# 侧对应 SceneryPloppableUISystem.RequestOptionalIcon：
 *   常规建筑只认 AIL 写入的 coui://ail/ 地址；标志性/服务建筑在原版图集里有图，
 *   C# 会直接给出原版图标地址，所以这里对任何非空地址都信任，加载失败再回退。
 */
const STEP_MS = 60;            // 两次请求的最小间隔；越小首屏出图越快，越大越不抢主线程
const RECHECK_MS = 2400;       // 同一条目两次尝试的间隔（AIL 可能在启动后才解包完图标）
const MAX_ATTEMPTS = 24;       // 单次面板会话内每条目最多尝试次数，防止对永远没有图的条目无限重试
const RESPONSE_TIMEOUT_MS = 1500; // 发出查询后等 C# 回应的上限
const IMAGE_TIMEOUT_MS = 3000;    // 拿到地址后等图片真正加载完的上限

const CACHE_LIMIT = 400;       // 已验证缓存的条数上限（约两个屏幕的量），超出淘汰最久未用的
let nextSerial = 1;            // 每次请求的流水号，用来丢弃迟到的旧回应

/** 一个需要图标的条目：目录下标 i（告诉 C# 查哪条）+ 原版建筑名 key（缓存身份）。 */
export interface OptionalIconTarget {
    i: number;
    key: string;
}

// 模块级缓存：面板卸载后仍然保留（见文件头不变量 2）。Map 保持插入顺序，配合 remember() 做最久未用淘汰。
const verified = new Map<string, string>();

function remember(key: string, url: string): void {
    verified.delete(key);
    verified.set(key, url);
    if (verified.size > CACHE_LIMIT) verified.delete(verified.keys().next().value);
}

/**
 * 面板每次渲染调用一次，返回「目录下标 → 已验证可用的图标地址」。
 * 只有加载成功的图才会出现在返回值里；其余条目由调用方用分区图兜底。
 *
 * 同一时刻只处理一个条目（串行）：既避免几十个图片请求一起打到 Gameface，
 * 也让「滚动时丢弃已离开窗口的响应」有唯一的判断对象。
 */
export function useOptionalAilIcons(
    visible: OptionalIconTarget[],
    buffer: OptionalIconTarget[]
): ReadonlyMap<number, string> {
    // 仅用于强制重渲染；真正的数据走 ref，避免每次渲染重建调度器
    const [, refresh] = React.useState(0);
    const targets = React.useRef<OptionalIconTarget[]>([]);
    const pump = React.useRef<() => void>(() => {});
    targets.current = [...visible, ...buffer];
    // 窗口内容的指纹：滚动、筛选、切存档导致可见条目变化时，它就会变
    const targetKey = targets.current.map((t) => `${t.i}:${t.key}`).join(",");

    // 窗口内容一变就唤醒一次调度。注意这里刻意不设「面板开了多久就停」的判断：
    // 用户可能开着面板很久以后才改筛选，那时新露出的条目仍然必须能加载（不变量 3）。
    React.useEffect(() => {
        const timer = setTimeout(() => pump.current(), STEP_MS);
        return () => clearTimeout(timer);
    }, [targetKey]);

    // 调度器只在挂载时建一次（依赖数组为空），之后全靠上面那个 effect 调 pump.current()
    React.useEffect(() => {
        const engine = (window as any).engine;
        if (!engine) return;
        let disposed = false;
        let active: OptionalIconTarget & { serial: number } | null = null; // 当前正在处理的条目
        let image: HTMLImageElement | null = null;                        // 正在加载的图片
        let timer: ReturnType<typeof setTimeout> | null = null;            // 当前条目的超时计时器
        let wake: ReturnType<typeof setTimeout> | null = null;             // 「下次调度」的唤醒计时器
        let wakeAt = 0;                                                    // 唤醒计时器的到期时刻
        let lastDispatchAt = 0;                                            // 上次发出请求的时刻（用于最小间隔）
        // 尝试次数与上次尝试时刻只活在本次面板会话里：
        // 重开面板会重新尝试仍然缺图的条目，而已经成功的图在模块级缓存里不会重查。
        const tried = new Map<string, number>();
        const lastTry = new Map<string, number>();

        const clearTimer = () => { if (timer) clearTimeout(timer); timer = null; };
        // 安排一次调度；如果已有一个更早（或同样早）的唤醒在排队，就不重复安排
        const schedule = (delay: number) => {
            if (disposed) return;
            const due = Date.now() + delay;
            if (wake && wakeAt <= due) return;
            if (wake) clearTimeout(wake);
            wakeAt = due;
            wake = setTimeout(() => { wake = null; wakeAt = 0; pump.current(); }, delay);
        };

        /** 调度器主体：挑一个该处理的条目并向 C# 发请求。同一时刻只处理一个。 */
        const next = () => {
            if (disposed || active) return;           // 已卸载，或上一个还没处理完
            if (wake) { clearTimeout(wake); wake = null; wakeAt = 0; } // 自己被提前唤醒了，取消排队的唤醒
            const now = Date.now();
            if (now - lastDispatchAt < STEP_MS) { schedule(STEP_MS); return; } // 距上次请求太近，稍后再来

            // 挑选规则：按可见顺序找第一个「没缓存成功、没用完尝试次数、距上次尝试够久」的条目；
            // 同时记下那些还在冷却中的条目最早何时到期，后面据此安排下一次调度。
            let pick: OptionalIconTarget | null = null;
            let earliest = Infinity;
            for (const target of targets.current) {
                if (verified.has(target.key)) continue;
                if ((tried.get(target.key) ?? 0) >= MAX_ATTEMPTS) continue;
                const due = (lastTry.get(target.key) ?? 0) + RECHECK_MS;
                if (now >= due) { pick = target; break; }
                if (due < earliest) earliest = due;
            }

            if (!pick) {
                // 可见条目要么已有图，要么在冷却中：等到最早的冷却到期再看
                if (earliest !== Infinity) schedule(Math.max(STEP_MS, earliest - now));
                return;
            }

            const serial = nextSerial++;
            const selected = pick;
            tried.set(selected.key, (tried.get(selected.key) ?? 0) + 1);
            lastTry.set(selected.key, now);
            lastDispatchAt = now;
            active = { ...selected, serial };
            // C# 没在时限内回应：按失败处理，稍后重试
            timer = setTimeout(() => {
                if (active?.serial !== serial) return;
                active = null;
                clearTimer();
                schedule(RECHECK_MS);
            }, RESPONSE_TIMEOUT_MS);
            // 请求格式 "下标:流水号"；C# 原样带回流水号，用于核对回应对应哪次请求
            engine.trigger("ssp.requestOptionalIcon", `${selected.i}:${serial}`);
        };
        pump.current = next;

        /** 收到 C# 回应（格式 { i, s, url }）。 */
        const onResult = (payload: any) => {
            let result: { i: number; s: number; url: string };
            try { result = JSON.parse(typeof payload === "string" ? payload : payload?.value); }
            catch { return; } // 订阅建立瞬间会重放一次空值或旧值，忽略
            // 流水号/下标对不上 = 迟到的旧回应，丢弃（对应不变量 1 之外的一道保险）
            if (!active || disposed || result.i !== active.i || result.s !== active.serial) return;
            const target = active;
            clearTimer();

            // 用户在等待期间滚动了页面，该条目已离开窗口：不再为它发起图片加载
            const stillVisible = targets.current.some((t) => t.key === target.key && t.i === target.i);
            if (!stillVisible) { active = null; schedule(STEP_MS); return; }
            // C# 返回空地址 = 这个建筑没有可用图标，隔一段再试（AIL 可能还没就绪）
            if (typeof result.url !== "string" || result.url.length === 0) {
                active = null;
                schedule(RECHECK_MS);
                return;
            }

            // 地址有了，但必须真的加载成功才算数——否则会把破图交给条目显示
            image = document.createElement("img");
            const done = (success: boolean) => {
                if (disposed || active?.serial !== target.serial) return; // 已被更新的请求取代
                clearTimer();
                if (image) { image.onload = null; image.onerror = null; image = null; }
                if (success) {
                    remember(target.key, result.url);
                    refresh((v) => v + 1); // 触发重渲染，条目此时才能从返回值里拿到地址
                }
                active = null;
                schedule(success ? STEP_MS : RECHECK_MS);
            };
            image.onload = () => done(true);
            image.onerror = () => done(false);
            timer = setTimeout(() => done(false), IMAGE_TIMEOUT_MS);
            image.src = result.url;
        };

        engine.on("ssp.optionalIconResult.update", onResult);
        engine.trigger("ssp.optionalIconResult.subscribe");
        // 首次调度不在这里触发，而是等上面那个「窗口内容变化」的 effect —— 保证订阅先建立好
        return () => {
            disposed = true;
            pump.current = () => {};
            clearTimer();
            if (wake) clearTimeout(wake);
            if (image) { image.onload = null; image.onerror = null; }
            engine.off("ssp.optionalIconResult.update", onResult);
        };
    }, []);

    // 每次渲染把当前窗口内已有缓存的条目整理成 Map 返回；没有的条目不出现在结果里
    const shown = new Map<number, string>();
    for (const target of targets.current) {
        const url = verified.get(target.key);
        if (url) shown.set(target.i, url);
    }
    return shown;
}
