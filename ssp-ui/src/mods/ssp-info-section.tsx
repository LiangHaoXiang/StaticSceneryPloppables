// 信息面板「用户创作内容」卡的前端一侧。职责：把原版模组卡的渲染器登记到我们的 C# 卡片类型上（登记键是 C# 类的全名）。
// 位置：由 index.tsx 调用；C# 侧只决定显不显示并只传 modId，卡片内容（名称 / 作者 / 版本 / 订阅数）由原版渲染器自己从平台取。
// 注意：卡片的外框只有原版渲染器能画出来，用 cs2/ui 的面板组件拼不出同样的样子；
//   找不到原版渲染器时（游戏更新可能改名）静默跳过，不要影响信息面板的其它部分。
// 相关：StaticSceneryPloppables/SspModInfoSection.cs、index.tsx。

export const SSP_INFO_SECTION_TYPE = "StaticSceneryPloppables.SspModInfoSection";
const NATIVE_PDX_TYPE = "Game.UI.InGame.PdxModsSection";

export const ExtendSelectedInfoSections = (registry: Record<string, any>) => {
    try {
        const nativePdx = registry?.[NATIVE_PDX_TYPE];
        if (nativePdx) {
            registry[SSP_INFO_SECTION_TYPE] = nativePdx;
        } else {
            // 原生渲染器缺失（游戏更新改名等）：不注册，section 静默不渲染，不影响信息面板其它部分
            console.error("[SSP] info: native PdxMods section renderer not found, card disabled (not an error)");
        }
    } catch (e) {
        console.error("[SSP] info section registry extend failed (not an error): " + e);
    }
    return registry;
};
