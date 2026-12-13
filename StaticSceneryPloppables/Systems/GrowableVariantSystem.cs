// 目录工厂。职责：给每栋收录的原版建筑生成一份「去掉属性的克隆」（名字加 SSP_S_ 前缀），并登记成面板用的目录。
// 位置：进入城市后才开始工作；产出的目录由 SceneryPloppableUISystem 推给前端，克隆由 Tools/SceneryPlacementTool 用来放置。
// 注意（改这里之前必读）：①克隆时拷过来的数组与原版建筑共享，要改必须新建数组再赋回，不能原地修改；
//   ②不能克隆路网（NetPrefab），放置时会原生崩溃；③SSP_S_ 名字和克隆的身份不能变，否则玩家存档里的建筑会变成白模。
// 相关：SceneryPloppableUISystem.cs、Tools/SceneryPlacementTool.cs、Localization/PrefabNamePatcher.cs。

using System.Collections.Generic;
using System.Reflection;
using Colossal.Entities;
using Game;
using Game.Economy;
using Game.Prefabs;
using Game.SceneFlow;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace StaticSceneryPloppables.Systems
{
    /// <summary>
    /// 目录工厂：为每个收录的原版建筑生成「剥离版 BuildingPrefab」（SSP_S_ 前缀，摘除属性来源组件，
    /// 保留网格/地皮声明 ObjectSubAreas/随机装饰 SpawnableObject）并登记目录条目。
    /// 收录范围：分区生长建筑（SpawnableBuilding）+ 标志性建筑（SignatureBuilding）
    /// + 八类服务建筑（ServiceObject：教育/医疗/垃圾/消防/治安行政/通讯/交通/公园）。
    /// 生成节奏：分帧预算（每 tick ≤BatchSize 个且 ≤约 3ms）；放置一律经 SceneryPlacementTool（Create 模式）。
    /// </summary>
    public partial class GrowableVariantSystem : GameSystemBase
    {
        public const string Prefix = "SSP_";
        public const string StrippedPrefix = "SSP_S_";

        /// <summary>收录的服务建筑 CityService 类别 → 面板页签 key（与前端 ZONE_TABS 对应）。</summary>
        private static readonly Dictionary<Game.City.CityService, string> ServiceZones = new Dictionary<Game.City.CityService, string>
        {
            [Game.City.CityService.Education] = "Education",
            [Game.City.CityService.HealthcareAndDeathcare] = "Healthcare",
            [Game.City.CityService.GarbageManagement] = "Garbage",
            [Game.City.CityService.FireAndRescue] = "FireRescue",
            [Game.City.CityService.PoliceAndAdministration] = "PoliceAdmin",
            [Game.City.CityService.Communications] = "Communications",
            [Game.City.CityService.Transportation] = "Transportation",
            [Game.City.CityService.ParksAndRecreation] = "Parks",
        };

        private const int BatchSize = 40;        // 每帧最多处理的建筑数
        private const int ProgressPushEvery = 250; // 构建期间每新增这么多条，界面桥就推一次阶段性目录（面板上的进度才会动）
        private const double FrameBudgetMs = 3;  // 每帧在该系统上最多花的时间（ms）

        /// <summary>目录条目：UI 面板搜索/筛选/展示/选择所需信息。</summary>
        public class CatalogEntry
        {
            public BuildingPrefab Source;   // 原版源建筑：AIL 迟到时按可见项重读当前图标
            public BuildingPrefab Building; // 剥离建筑本体：直接放置用
            public string Name;      // 本地化显示名（Find It 同源）
            public string RawName;   // 内部 prefab 名（搜索兜底）
            public string IconUrl;   // 建目录时源建筑 m_Icon 的快照（仅供 LogIconSummary 诊断；面板图标走 AIL 按需查询，不推给 UI）
            public string Zone;      // Residential/Commercial/Industrial/Office 或服务页签 key（教育/医疗/垃圾/消防/治安行政/通讯/交通/公园）
            public string Density;   // Low/Medium/High/""（zone 名解析）
            public int Level;        // 1-5
            public int LotW;         // 面宽（格）
            public int LotD;         // 进深（格）

            // ---- 序列化预计算（构建期算一次，避免每次推送重复 Escape/Regex）----
            public bool NameHasInfo;     // 名字里已含 Lx/宽x深 → UI 不再显示小字
            public string NameJson;      // 已转义的 JSON 字符串内容
            public string RawNameJson;
            public bool IsSignature;     // 标志性建筑（密度单列 Signature 档）
            public bool IsService;       // 服务建筑（八类之一；图标走原版图路径）
            public bool IsMixed;         // 混合型住宅（住宅属性 + 可售卖/可制造）
            public string Style;         // 风格："EU"（欧美）/ "NA"（北美）/ ""（不分）；先看 prefab 名前缀，再看主题对象
        }

        // 供 UISystem 读取的进程级目录
        public static readonly List<CatalogEntry> Catalog = new List<CatalogEntry>();

        /// <summary>剥离版 prefab 名 → 原版 prefab 的 titleId（用于补 Assets.NAME 词条，切换语言时可重新解析）。</summary>
        public static readonly Dictionary<string, string> PrefabTitleIds = new Dictionary<string, string>();
        public static bool BuildComplete { get; private set; }

        /// <summary>构建进度版本号：目录每新增 <see cref="ProgressPushEvery"/> 条升一次。界面桥据此决定要不要推阶段性目录。</summary>
        public static int BuildVersion { get; private set; }
        public static int TotalCandidates { get; private set; }

        private EntityQuery m_PrefabQuery;
        private PrefabSystem m_PrefabSystem;
        private Game.UI.InGame.PrefabUISystem m_PrefabUISystem;
        private bool m_ScanDone;

        /// <summary>目录构建计时（定位载入耗时用）。</summary>
        private System.Diagnostics.Stopwatch m_BuildSw;
        private int m_NextProgressLog = 500;
        // 分段计时：只在 DiagnosticsEnabled 时输出，平时仅累加几次 double 运算
        private double m_CloneMs;
        private double m_AddMs;
        private double m_EntryMs;
        private readonly List<BuildingPrefab> m_Pending = new List<BuildingPrefab>();

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_PrefabUISystem = World.GetOrCreateSystemManaged<Game.UI.InGame.PrefabUISystem>();
            m_PrefabQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new ComponentType[]
                {
                    ComponentType.ReadOnly<PrefabData>(),
                    ComponentType.ReadOnly<BuildingData>()
                }
            });
            RequireForUpdate(m_PrefabQuery);
            Mod.log.Warn("[SSP] catalog factory created");
        }

        protected override void OnUpdate()
        {
            if (BuildComplete)
            {
                return;
            }

            if (!m_ScanDone)
            {
                m_ScanDone = true;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ScanSources();
                sw.Stop();
                TotalCandidates = m_Pending.Count;
                Mod.log.Warn($"[SSP] scan done: {m_Pending.Count} growable buildings queued in {sw.ElapsedMilliseconds}ms");
                m_BuildSw = System.Diagnostics.Stopwatch.StartNew();
                return;
            }

            // 分帧预算生成：按时间预算而不是固定条数，避免不同机器上出现长时间卡帧
            int processed = 0;
            var budgetSw = System.Diagnostics.Stopwatch.StartNew();
            while (m_Pending.Count > 0 && processed < BatchSize)
            {
                var source = m_Pending[m_Pending.Count - 1];
                m_Pending.RemoveAt(m_Pending.Count - 1);
                processed++;
                BuildFor(source);

                if (processed >= 4 && budgetSw.Elapsed.TotalMilliseconds >= FrameBudgetMs)
                {
                    break;
                }
            }

            // 构建期间每新增 250 条升一次版本号。界面轮询重新订阅时拿到的是绑定缓存的旧值，
            // 不这么做的话面板上的「已 N 条」会停在第一次拿到的数字上，直到建完才跳到最终值
            int buildVersion = Catalog.Count / ProgressPushEvery;
            if (buildVersion != BuildVersion)
            {
                BuildVersion = buildVersion;
            }

            if (m_Pending.Count == 0)
            {
                // 目录构建完成 → 按用户规则排序一次（UI 收到即最终顺序）
                Catalog.Sort(CatalogComparer.Instance);
                BuildComplete = true;
                m_BuildSw?.Stop();
                Mod.log.Warn($"[SSP] BUILD COMPLETE: {Catalog.Count} entries in catalog, build took {m_BuildSw?.ElapsedMilliseconds ?? 0}ms");
                LogServiceSummary();
                if (Mod.DiagnosticsEnabled)
                {
                    LogIconSummary();
                }
                // 给剥离版 prefab 补 Assets.NAME[...] 词条（否则信息面板/提示显示原始 key）
                Localization.PrefabNamePatcher.SetMapping(PrefabTitleIds);

                if (Mod.DiagnosticsEnabled)
                {
                    Mod.log.Warn($"[SSP] build breakdown: clone={m_CloneMs:F0}ms, addPrefab={m_AddMs:F0}ms, entry+name={m_EntryMs:F0}ms");
                    LogSortSample();
                }
            }
            else if (Catalog.Count >= m_NextProgressLog)
            {
                // 每 500 条一条进度日志（原来是每 40 条，载入期白白写 80+ 行盘）
                while (Catalog.Count >= m_NextProgressLog)
                {
                    m_NextProgressLog += 500;
                }

                Mod.log.Warn($"[SSP] progress: {Catalog.Count}/{TotalCandidates}");
            }
        }

        /// <summary>构建期自检：按 ServiceZones 顺序打印各类服务建筑命中数（任一为 0 需回查识别链路）。</summary>
        private void LogServiceSummary()
        {
            var counts = new Dictionary<string, int>();
            for (int i = 0; i < Catalog.Count; i++)
            {
                var e = Catalog[i];
                if (e.IsService)
                {
                    counts.TryGetValue(e.Zone, out int n);
                    counts[e.Zone] = n + 1;
                }
            }

            // 跟随 ServiceZones 配置动态输出，新增类别无需改这里
            var sb = new System.Text.StringBuilder("[SSP] service summary:");
            foreach (var zone in ServiceZones.Values)
            {
                counts.TryGetValue(zone, out int n);
                sb.Append(' ').Append(zone).Append('=').Append(n);
            }

            Mod.log.Warn(sb.ToString());
        }

        /// <summary>构建期诊断：统计源建筑无图标快照的数量并抽样（仅写日志；面板显示不依赖这些快照）。</summary>
        private void LogIconSummary()
        {
            int empty = 0;
            int logged = 0;
            for (int i = 0; i < Catalog.Count; i++)
            {
                var e = Catalog[i];
                if (string.IsNullOrEmpty(e.IconUrl))
                {
                    empty++;
                    if (logged < 5)
                    {
                        Mod.log.Warn($"[SSP] empty icon url: {e.RawName} / name={e.Name}");
                        logged++;
                    }
                }
            }

            Mod.log.Warn($"[SSP] icon summary: {empty}/{Catalog.Count} entries have empty thumbnail url");
            for (int i = 0; i < Catalog.Count && i < 3; i++)
            {
                Mod.log.Warn($"[SSP] icon sample: {Catalog[i].RawName} -> {Catalog[i].IconUrl}");
            }
        }

        /// <summary>
        /// 第一步：扫描游戏里所有建筑 prefab，挑出要收录的，放进待处理队列 m_Pending。
        /// 之后的分帧构建只处理这个队列，不再全表扫描。
        /// </summary>
        private void ScanSources()
        {
            var entities = m_PrefabQuery.ToEntityArray(Allocator.Temp);
            try
            {
                foreach (var entity in entities)
                {
                    PrefabBase prefab = SafeGetPrefab(entity);
                    // 只要建筑；名字以 SSP_ 开头的是我们自己上次生成的克隆，跳过
                    if (prefab is not BuildingPrefab bp || bp.name.StartsWith(Prefix))
                    {
                        continue;
                    }

                    // 是否收录，看它属于下面三类中的哪一类：
                    bool included =
                        // ① 分区生长建筑：挂 SpawnableBuilding（住宅/商业/办公/工业等）
                        bp.Has<SpawnableBuilding>()
                        // ② 标志性建筑：挂 SignatureBuilding，没有 SpawnableBuilding；
                        //    实体侧由游戏的 LateInitialize 写入 SpawnableBuildingData，等级恒为 5
                        || bp.Has<SignatureBuilding>()
                        // ③ 服务建筑：挂 ServiceObject 且属于收录的八类之一（教育/医疗/垃圾/消防/治安行政/通讯/交通/公园）
                        || ServiceZoneOf(bp) != null;
                    if (!included)
                    {
                        continue;
                    }

                    // 等级去重：2 级外观与 1 级相同、4 级与 3 级相同 → 不建 prefab 也不进目录。
                    // 只有分区生长建筑有 2/4 级；标志性恒为 5 级，服务建筑没有等级（LevelOf 返回 0），不受影响。
                    int level = LevelOf(bp);
                    if (level == 2 || level == 4)
                    {
                        continue;
                    }

                    m_Pending.Add(bp);
                }
            }
            finally
            {
                entities.Dispose();
            }
        }

        /// <summary>
        /// 第二步：为一栋原版建筑生成克隆并登记目录条目。对 m_Pending 队列里的每一个调用一次（分帧进行）。
        /// 三件事：① 造出剥离版 prefab；② 注册进游戏的 prefab 系统；③ 在目录里加一条供面板显示。
        /// </summary>
        private void BuildFor(BuildingPrefab source)
        {
            // 兜底：2/4 级不建（ScanSources 已过滤，这里再挡一次，保证列表与 prefab 一致）
            int sourceLevel = LevelOf(source);
            if (sourceLevel == 2 || sourceLevel == 4)
            {
                return;
            }

            // ① 剥离版
            var phaseSw = System.Diagnostics.Stopwatch.StartNew();
            var stripped = CreateStrippedBuilding(source, StrippedPrefix + source.name);
            if (stripped != null)
            {
                m_CloneMs += phaseSw.Elapsed.TotalMilliseconds;
            }
            if (stripped == null)
            {
                return;
            }

            try
            {
                phaseSw.Restart();
                if (!m_PrefabSystem.AddPrefab(stripped, null, null, null))
                {
                    return;
                }
                m_PrefabSystem.UpdatePrefab(stripped); // 排队下帧 PrefabUpdate 初始化
                m_AddMs += phaseSw.Elapsed.TotalMilliseconds;
            }
            catch (System.Exception e)
            {
                Mod.log.Warn($"[SSP] stripped AddPrefab threw for {source.name}: {e.Message}");
                return;
            }

            // ② 目录条目（只登记展示信息，放置直接用上面的剥离建筑）
            phaseSw.Restart();
            var entry = BuildEntry(source);
            entry.Building = stripped; // 直接放置用（经 SceneryPlacementTool 的 Create 模式放置）
            m_EntryMs += phaseSw.Elapsed.TotalMilliseconds;

            // 信息面板/悬停提示按 "Assets.NAME[prefabName]" 查字典，先把我们的名字映射到原版名称
            if (!PrefabTitleIds.ContainsKey(stripped.name))
            {
                string titleId = TitleIdOf(source);
                if (!string.IsNullOrEmpty(titleId))
                {
                    PrefabTitleIds[stripped.name] = titleId;
                }
            }

            Catalog.Add(entry);
        }

        /// <summary>
        /// 解析服务建筑类别：ServiceObject → ServicePrefab 实体 → ServiceData.m_Service；
        /// 返回页签 key，非八类收录范围（或非服务建筑）返回 null。
        /// </summary>
        private string ServiceZoneOf(BuildingPrefab source)
        {
            try
            {
                if (source != null && source.TryGet<ServiceObject>(out var so) && so.m_Service != null
                    && m_PrefabSystem.TryGetEntity(so.m_Service, out var svcEntity)
                    && EntityManager.HasComponent<ServiceData>(svcEntity)
                    && ServiceZones.TryGetValue(
                        EntityManager.GetComponentData<ServiceData>(svcEntity).m_Service, out var key))
                {
                    return key;
                }
            }
            catch
            {
                // 服务数据缺失按非收录建筑处理
            }

            return null;
        }

        /// <summary>取建筑等级（SpawnableBuildingData.m_Level；取不到返回 0 表示不过滤）。</summary>
        private int LevelOf(BuildingPrefab source)        {
            try
            {
                if (m_PrefabSystem.TryGetEntity(source, out var entity)
                    && EntityManager.HasComponent<SpawnableBuildingData>(entity))
                {
                    return EntityManager.GetComponentData<SpawnableBuildingData>(entity).m_Level;
                }
            }
            catch
            {
                // 取不到按 0 处理
            }

            return 0;
        }

        /// <summary>构建目录条目：本地化名（Find It 同源）、图标、zone/等级/密度/宽深。</summary>
        private CatalogEntry BuildEntry(BuildingPrefab source)
        {
            string zone = "";
            string density = "";
            int level = 0;
            bool isSignature = source.Has<SignatureBuilding>();
            string serviceZone = isSignature ? null : ServiceZoneOf(source); // 服务页签 key（八类之一）
            // IconUrl 仅供诊断日志（LogIconSummary）：面板图标走 AIL 按需查询/原版图，目录 JSON 不含图标字段。
            // 诊断关闭时跳过整条 GetIcon 链路（每条目一次源建筑查询 + 分区兜底查询）。
            string icon = Mod.DiagnosticsEnabled ? SafeIcon(source) : "";

            try
            {
                if (m_PrefabSystem.TryGetEntity(source, out var srcEntity)
                    && EntityManager.HasComponent<SpawnableBuildingData>(srcEntity))
                {
                    var spawnData = EntityManager.GetComponentData<SpawnableBuildingData>(srcEntity);
                    level = spawnData.m_Level;
                    if (m_PrefabSystem.TryGetPrefab<ZonePrefab>(spawnData.m_ZonePrefab, out var zonePrefab))
                    {
                        if (zonePrefab.m_Office)
                        {
                            zone = "Office";
                        }
                        else
                        {
                            var zoneEntity = m_PrefabSystem.GetEntity(zonePrefab);
                            if (EntityManager.HasComponent<ZoneData>(zoneEntity))
                            {
                                zone = EntityManager.GetComponentData<ZoneData>(zoneEntity).m_AreaType.ToString();
                            }
                        }

                        string zn = zonePrefab.name ?? "";
                        if (zn.Contains("Low")) density = "Low";
                        else if (zn.Contains("Medium")) density = "Medium";
                        else if (zn.Contains("High")) density = "High";

                        // 标志性建筑单列为一种「密度」筛选类型（等级恒 5）
                        if (isSignature)
                        {
                            density = "Signature";
                        }

                        // 没有源图时以分区 SVG 兜底；不猜 thumbnail:// URI（现版本只读图集，缺图不能自动生成）。
                        if (icon.Length == 0 && Mod.DiagnosticsEnabled)
                        {
                            icon = SafeIcon(zonePrefab);
                        }
                    }
                }
            }
            catch
            {
                // 元数据缺失不阻塞目录
            }

            // 服务建筑：Zone 直接用页签 key（教育/医疗/垃圾/消防/治安行政/通讯/交通/公园），不参与密度与等级
            if (serviceZone != null)
            {
                zone = serviceZone;
            }

            var entry = new CatalogEntry
            {
                Source = source,       // 原版源建筑引用：面板按可见项查询其当前 AIL 图标
                Name = LocalizedName(source),
                RawName = source.name,
                IconUrl = icon, // 仅供构建期诊断日志；UI 面板图标不再使用此快照（走 AIL 按需查询 + 分区图兜底）
                Zone = zone,
                Density = density,
                Level = level,
                LotW = source.m_LotWidth,
                LotD = source.m_LotDepth
            };

            // 构建期一次算好：JSON 转义 + 「名字里是否已含等级/尺寸」
            entry.NameJson = JsonEscape(entry.Name);
            entry.RawNameJson = JsonEscape(entry.RawName);
            entry.NameHasInfo = System.Text.RegularExpressions.Regex.IsMatch(
                entry.Name ?? string.Empty, @"(L\d|\d+x\d)");
            entry.IsSignature = isSignature;
            entry.IsService = serviceZone != null;

            // 风格：原版 prefab 名以 EU_ / NA_ 前缀区分欧美/北美，其余归入「全部」
            if (source.name.StartsWith("EU_"))
            {
                entry.Style = "EU";
            }
            else if (source.name.StartsWith("NA_"))
            {
                entry.Style = "NA";
            }
            else
            {
                entry.Style = "";
            }

            // 风格：优先用主题（ThemeObject.m_Theme），其次用 prefab 名 EU_/NA_ 前缀
            if (entry.Style.Length == 0)
            {
                try
                {
                    if (source.TryGet<ThemeObject>(out var themeObject) && themeObject.m_Theme != null)
                    {
                        string themeName = themeObject.m_Theme.name ?? string.Empty;
                        string themePrefix = themeObject.m_Theme.assetPrefix ?? string.Empty;
                        if (themePrefix.IndexOf("EU", System.StringComparison.OrdinalIgnoreCase) >= 0
                            || themeName.IndexOf("Europe", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            entry.Style = "EU";
                        }
                        else if (themePrefix.IndexOf("NA", System.StringComparison.OrdinalIgnoreCase) >= 0
                            || themeName.IndexOf("North", System.StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            entry.Style = "NA";
                        }
                    }
                }
                catch
                {
                    // 主题缺失不影响目录
                }
            }

            // 混合型住宅：住宅属性 > 0 且可售卖或可制造（与游戏 PropertyUtils.IsMixedBuilding 同判据）
            if (zone == "Residential")
            {
                try
                {
                    if (m_PrefabSystem.TryGetEntity(source, out var propEntity)
                        && EntityManager.HasComponent<BuildingPropertyData>(propEntity))
                    {
                        var prop = EntityManager.GetComponentData<BuildingPropertyData>(propEntity);
                        entry.IsMixed = prop.m_ResidentialProperties > 0
                            && (prop.m_AllowedSold != Resource.NoResource
                                || prop.m_AllowedManufactured != Resource.NoResource);
                    }
                }
                catch
                {
                    // 元数据缺失按纯住宅处理
                }
            }

            return entry;
        }

        /// <summary>
        /// 目录排序（8 级比较；分区含八类服务，密度含「标志性」档）：
        /// ① 分区：住宅 → 混合居民区 → 商业 → 办公 → 工业 → 八类服务（教育/医疗/垃圾/消防/治安行政/通讯/交通/公园）→ 未知
        /// ② 密度：无密度 → 低 → 中 → 高 → 标志性
        /// ③ 占地总面积（面宽×进深）小的在前
        /// ④ 面宽小的在前
        /// ⑤ 进深小的在前
        /// ⑥ 无等级最前，然后等级小的在前
        /// ⑦ 标志性建筑排在常规建筑之后（密度单列后通常已在②分离，此级兜底同密度混排场景）
        /// ⑧ 名称按字母/数字自然顺序
        /// 完全相等时按内部名兜底，保证顺序稳定。
        /// 每一级只有在前一级比较结果相等时才轮到（即先按分区排，同分区内再按密度排，以此类推）。
        /// 排序只在目录构建完成时执行一次，之后整份目录推给前端，前端不再重排。
        /// </summary>
        private sealed class CatalogComparer : IComparer<CatalogEntry>
        {
            public static readonly CatalogComparer Instance = new CatalogComparer();

            public int Compare(CatalogEntry a, CatalogEntry b)
            {
                if (ReferenceEquals(a, b))
                {
                    return 0;
                }

                // 约定：null 排在最后
                if (a == null || b == null)
                {
                    return a == null ? 1 : -1;
                }

                // ① 分区
                int c = ZoneRank(a).CompareTo(ZoneRank(b));
                if (c != 0)
                {
                    return c;
                }

                // ② 密度
                c = DensityRank(a.Density).CompareTo(DensityRank(b.Density));
                if (c != 0)
                {
                    return c;
                }

                // ③ 占地总面积
                c = (a.LotW * a.LotD).CompareTo(b.LotW * b.LotD);
                if (c != 0)
                {
                    return c;
                }

                // ④ 面宽
                c = a.LotW.CompareTo(b.LotW);
                if (c != 0)
                {
                    return c;
                }

                // ⑤ 进深
                c = a.LotD.CompareTo(b.LotD);
                if (c != 0)
                {
                    return c;
                }

                // ⑥ 等级
                c = LevelRank(a.Level).CompareTo(LevelRank(b.Level));
                if (c != 0)
                {
                    return c;
                }

                // ⑦ 标志性排后
                c = (a.IsSignature ? 1 : 0).CompareTo(b.IsSignature ? 1 : 0);
                if (c != 0)
                {
                    return c;
                }

                // ⑧ 名称按「字母/数字」自然顺序（a 在 b 前、1 在 2 前、2 在 10 前）
                c = NaturalCompare(a.Name, b.Name);
                if (c != 0)
                {
                    return c;
                }

                // 以上全部相等：用内部名兜底，保证排序结果稳定
                return string.CompareOrdinal(a.RawName ?? string.Empty, b.RawName ?? string.Empty);
            }

            /// <summary>分区顺序：住宅 0、混合 1、商业 2、办公 3、工业 4、教育 5、医疗 6、垃圾 7、消防 8、治安行政 9、通讯 10、交通 11、公园 12、未知 13。</summary>
            private static int ZoneRank(CatalogEntry e)
            {
                switch (e.Zone)
                {
                    case "Residential": return e.IsMixed ? 1 : 0;   // 住宅与混合型住宅的 Zone 相同，靠 IsMixed 区分先后
                    case "Commercial": return 2;
                    case "Office": return 3;
                    case "Industrial": return 4;
                    case "Education": return 5;
                    case "Healthcare": return 6;
                    case "Garbage": return 7;
                    case "FireRescue": return 8;
                    case "PoliceAdmin": return 9;
                    case "Communications": return 10;
                    case "Transportation": return 11;
                    case "Parks": return 12;
                    default: return 13;                              // 认不出的分区统一排最后
                }
            }

            /// <summary>密度顺序：无密度 0、低 1、中 2、高 3、标志性 4、其它 5。服务建筑密度为空，所以排在同分区最前。</summary>
            private static int DensityRank(string density)
            {
                switch (density)
                {
                    case "Low": return 1;
                    case "Medium": return 2;
                    case "High": return 3;
                    case "Signature": return 4;
                    case "": return 0;
                    default: return 5;
                }
            }

            /// <summary>
            /// 自然顺序比较（类似资源管理器里文件名的排法）：逐字符比较，不分大小写；
            /// 遇到连续数字时按数值大小比，所以 "Item 2" 排在 "Item 10" 前面。
            /// 实现：两边都在数字上时，先各吞掉整段数字，去掉前导零后「位数少的小」；
            /// 位数相同再逐位比较；数字段相等则继续比后面的字符。
            /// </summary>
            private static int NaturalCompare(string a, string b)
            {
                a ??= string.Empty;
                b ??= string.Empty;
                int i = 0;
                int j = 0;
                while (i < a.Length && j < b.Length)
                {
                    char ca = a[i];
                    char cb = b[j];
                    bool da = char.IsDigit(ca);
                    bool db = char.IsDigit(cb);

                    if (da && db)
                    {
                        int si = i;
                        int sj = j;
                        while (i < a.Length && char.IsDigit(a[i])) i++;
                        while (j < b.Length && char.IsDigit(b[j])) j++;

                        // 跳过前导 0 后按长度、再按字典序比较
                        int ai = si;
                        int bj = sj;
                        while (ai < i && a[ai] == '0') ai++;
                        while (bj < j && b[bj] == '0') bj++;
                        int la = i - ai;
                        int lb = j - bj;
                        if (la != lb)
                        {
                            return la < lb ? -1 : 1;
                        }

                        for (int k = 0; k < la; k++)
                        {
                            if (a[ai + k] != b[bj + k])
                            {
                                return a[ai + k] < b[bj + k] ? -1 : 1;
                            }
                        }

                        continue;
                    }

                    char ua = char.ToUpperInvariant(ca);
                    char ub = char.ToUpperInvariant(cb);
                    if (ua != ub)
                    {
                        return ua < ub ? -1 : 1;
                    }

                    i++;
                    j++;
                }

                int restA = a.Length - i;
                int restB = b.Length - j;
                if (restA == restB)
                {
                    return string.CompareOrdinal(a, b); // 完全同前缀时保持稳定
                }

                return restA < restB ? -1 : 1;
            }

            /// <summary>无等级（0）排最前，其余按等级升序。</summary>
            private static int LevelRank(int level) => level <= 0 ? 0 : level;
        }

        /// <summary>JSON 字符串转义（构建期执行一次，推送时直接拼接）。</summary>
        internal static string JsonEscape(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            if (s.IndexOf('\\') < 0 && s.IndexOf('"') < 0 && s.IndexOf('\n') < 0 && s.IndexOf('\r') < 0 && s.IndexOf('\t') < 0)
            {
                return s; // 绝大多数情况无需处理，直接复用原字符串
            }

            return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
        }

        /// <summary>读取 prefab 当前图标 URI（可为 AIL PNG/SVG；不会生成 thumbnail://）。</summary>
        private static string SafeIcon(PrefabBase prefab)
        {
            try
            {
                return prefab == null ? "" : (Game.UI.ImageSystem.GetIcon(prefab) ?? "");
            }
            catch
            {
                return "";
            }
        }

        /// <summary>本地化显示名（Find It GetAssetName 同款）：标题键查字典，兜底内部名格式化。</summary>
        private string LocalizedName(BuildingPrefab source)
        {
            try
            {
                if (m_PrefabSystem.TryGetEntity(source, out var srcEntity))
                {
                    m_PrefabUISystem.GetTitleAndDescription(srcEntity, out var titleId, out _);
                    if (titleId != null
                        && GameManager.instance.localizationManager.activeDictionary.TryGetValue(titleId, out var name)
                        && name != null)
                    {
                        return name;
                    }
                }
            }
            catch
            {
            }

            return (source.name ?? "").Replace('_', ' ');
        }

        /// <summary>取原版建筑的 titleId（如 Assets.NAME[EU_CommercialLow01_L2_5x6]）。</summary>
        private string TitleIdOf(BuildingPrefab source)
        {
            try
            {
                if (m_PrefabSystem.TryGetEntity(source, out var entity))
                {
                    m_PrefabUISystem.GetTitleAndDescription(entity, out var titleId, out _);
                    return titleId;
                }
            }
            catch
            {
            }

            return null;
        }

        /// <summary>
        /// 剥离版白名单 BuildingPrefab：保留网格/地皮(ObjectSubAreas)/随机装饰(SpawnableObject)声明
        /// 与基础 UI/主题组件；摘除 SpawnableBuilding（属性来源）与 ObsoleteIdentifiers；asset 置空。
        /// </summary>
        private BuildingPrefab CreateStrippedBuilding(BuildingPrefab src, string newName)
        {
            try
            {
                var clone = (BuildingPrefab)PrefabBase.Create(typeof(BuildingPrefab), newName);
                CopyFields(src, clone, skipComponents: true);

                CopyComponentIfPresent<ObjectSubAreas>(src, clone);       // 地皮表面声明（占位 AreaPrefab+节点）
                CopyComponentIfPresent<ObjectSubObjects>(src, clone);     // 静态装饰子物体声明

                // 过滤路由标记类子物体：站台标记（TransportStop）等隐形 marker 带路由连接声明
                // （如火车站台「轨道进/行人出」）→ 放置校验 ValidateStop 找不到轨道/道路车道时
                // 弹 NoTrackAccess/NoRoadAccess 并阻止放置。标记无网格无装饰，删除零视觉变化；
                // 保留 ParkingSpace（停车功能已验证依赖）。浅拷贝共享数组 → 新建数组赋回。
                if (clone.TryGet<ObjectSubObjects>(out var subObjs) && subObjs.m_SubObjects != null && subObjs.m_SubObjects.Length > 0)
                {
                    var keptObjs = new List<ObjectSubObjectInfo>(subObjs.m_SubObjects.Length);
                    foreach (var so in subObjs.m_SubObjects)
                    {
                        var op = so.m_Object;
                        if (op != null && (op.Has<TransportStop>() || op.Has<WorkStop>()
                            || op.Has<TakeoffLocation>() || op.Has<MailBox>()))
                        {
                            continue;
                        }

                        keptObjs.Add(so);
                    }

                    if (keptObjs.Count != subObjs.m_SubObjects.Length)
                    {
                        subObjs.m_SubObjects = keptObjs.ToArray();
                    }
                }

                CopyComponentIfPresent<ObjectSubNets>(src, clone);        // 附属线网声明（车道/路径/轨道/输电线等）
                CopyComponentIfPresent<SpawnableObject>(src, clone);      // 随机装饰组（概率+随机组）

                // 过滤功能性子网：输电线/轨道/水管/水道在克隆放置后会成为真实市政网络 →
                // NetXPSystem 按长度发经验（交通建筑连接轨道大额触发）、输电线节点未接入电网弹
                // 「需要连接电缆」提示。保留道路与人行道（车道/停车/行人功能已验证依赖它们）。
                // 注意：CopyComponentIfPresent 是浅拷贝，m_SubNets 数组与源 prefab 共享 →
                // 必须新建数组赋回，绝不能原地改写（会破坏原版建筑声明）。
                if (clone.TryGet<ObjectSubNets>(out var subNets) && subNets.m_SubNets != null && subNets.m_SubNets.Length > 0)
                {
                    var keptNets = new List<ObjectSubNetInfo>(subNets.m_SubNets.Length);
                    foreach (var entry in subNets.m_SubNets)
                    {
                        var net = entry.m_NetPrefab;
                        if (net is PowerLinePrefab || net is TrackPrefab || net is PipelinePrefab || net is WaterwayPrefab)
                        {
                            continue;
                        }

                        keptNets.Add(entry);
                    }

                    if (keptNets.Count != subNets.m_SubNets.Length)
                    {
                        subNets.m_SubNets = keptNets.ToArray();
                    }
                }

                CopyComponentIfPresent<UIObject>(src, clone);             // UI 索引/图标
                CopyComponentIfPresent<ThemeObject>(src, clone);          // 主题
                CopyComponentIfPresent<FloatingObject>(src, clone);
                CopyComponentIfPresent<UnderwaterObject>(src, clone);
                CopyComponentIfPresent<DestructibleObject>(src, clone);
                CopyComponentIfPresent<BuildingTerraformOverride>(src, clone);
                CopyComponentIfPresent<EditorAssetCategoryOverride>(src, clone);

                // 源建筑无图标时给剥离版留 thumbnail:// 候选（供建筑编辑器等其他 UI 尝试）。
                // 注意：当前版本该 URI 只查预制图集，生长建筑不在图集中 → 多半加载失败并回退，
                // 面板自身不依赖它（走 ssp.requestOptionalIcon 的 AIL 查询 + 分区图兜底）。
                if (clone.TryGet<UIObject>(out var uiObject))
                {
                    // 克隆一律与原版 UI 分组脱钩：源建筑（标志楼/服务建筑等）的 UIObject.m_Group
                    // 指向原版菜单分组，注册时会被 m_Group.AddElement() 收进该分组 →
                    // 激活放置工具会呼出原版对应面板，克隆也会混入原版菜单/选楼列表。
                    if (uiObject.m_Group != null)
                    {
                        uiObject.m_Group = null;
                    }

                    if (string.IsNullOrEmpty(uiObject.m_Icon))
                    {
                        uiObject.m_Icon = src.thumbnailUrl;
                    }
                }

                clone.isDirty = true;
                clone.asset = null; // 落盘由用户数据库接管；继承源引用会写官方 .cok 包
                return clone;
            }
            catch (System.Exception e)
            {
                Mod.log.Warn($"[SSP] CreateStrippedBuilding failed for {src.name}: {e.GetType().Name} {e.Message}");
                return null;
            }
        }

        private void CopyComponentIfPresent<T>(BuildingPrefab src, BuildingPrefab dst) where T : ComponentBase
        {
            if (!src.TryGet<T>(out var srcComp))
            {
                return;
            }

            var newComp = (ComponentBase)ScriptableObject.CreateInstance(typeof(T));
            newComp.name = srcComp.name;
            CopyFields(srcComp, newComp, skipComponents: false);
            newComp.prefab = dst;
            dst.components.Add(newComp);
        }

        /// <summary>
        /// 反射字段缓存：<c>Type.GetFields</c> 每次都会返回新数组，而目录构建要跑 3 万多次拷贝，
        /// 逐个类型缓存（含继承链展开）是启动耗时的主要优化点。
        /// </summary>
        private static readonly Dictionary<System.Type, FieldInfo[]> FieldsCache =
            new Dictionary<System.Type, FieldInfo[]>();

        private static FieldInfo[] GetFieldsFor(System.Type type)
        {
            if (FieldsCache.TryGetValue(type, out var cached))
            {
                return cached;
            }

            var list = new List<FieldInfo>();
            var walk = type;
            const BindingFlags Flags = BindingFlags.Public | BindingFlags.Instance;
            while (walk != null && walk != typeof(object))
            {
                foreach (var field in walk.GetFields(Flags))
                {
                    if (!field.IsStatic && !field.IsInitOnly)
                    {
                        list.Add(field);
                    }
                }

                walk = walk.BaseType;
            }

            var fields = list.ToArray();
            FieldsCache[type] = fields;
            return fields;
        }

        /// <summary>反射逐字段浅拷贝（公有实例字段，含继承链；跳过 name/components）。</summary>
        private static void CopyFields(object src, object dst, bool skipComponents)
        {
            var fields = GetFieldsFor(src.GetType());
            for (int i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field.Name == "name" || (skipComponents && field.Name == "components"))
                {
                    continue;
                }

                try
                {
                    field.SetValue(dst, field.GetValue(src));
                }
                catch
                {
                    // 个别特殊字段跳过，不阻塞整体
                }
            }
        }

        /// <summary>按实体取 prefab；取不到（比如实体对应的不是 prefab）返回 null，不抛异常。</summary>
        private PrefabBase SafeGetPrefab(Entity entity)
        {
            try
            {
                return m_PrefabSystem.GetPrefab<PrefabBase>(entity);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>诊断：打印排序后前 15 条，核对八级排序规则（仅 DiagnosticsEnabled）。</summary>
        private void LogSortSample()
        {
            int n = System.Math.Min(15, Catalog.Count);
            for (int i = 0; i < n; i++)
            {
                var e = Catalog[i];
                Mod.log.Warn($"[SSP] sort[{i}] {e.Zone} {e.LotW}x{e.LotD} L{e.Level} sig={e.IsSignature} {e.RawName}");
            }
        }
    }
}
