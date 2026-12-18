// 界面词条表。职责：提供面板上所有文字的 11 种语言版本，注册进游戏的本地化字典后由前端按 SSP.LABEL[键名] 取用。
// 位置：Mod.OnLoad 时整表注册；前端取值和英文兜底在 ssp-ui/src/mods/ssp-panel.tsx。
// 注意：Keys 与每种语言的数组按「位置」一一对应，加词条要在所有语言数组的同一位置加；
//   改了 Keys 就要同步前端那张英文兜底表（FALLBACK_EN），并核对每种语言的条目数等于 Keys 的条目数。
// 相关：ssp-ui/src/mods/ssp-panel.tsx、Mod.cs。

using System.Collections.Generic;
using Colossal;

namespace StaticSceneryPloppables.Localization
{
    /// <summary>
    /// 模组 UI 词条，经 <c>localizationManager.AddSource(localeId, source)</c> 注入游戏本地化字典
    /// （Find It / BetterBulldozer / PowerlineCapacityMod 同款），UI 侧 <c>translate("SSP.LABEL[Key]")</c> 取值，
    /// 因此游戏选项切语言时文案即时跟随。
    ///
    /// 覆盖语言：en / zh-HANS / zh-HANT / de / fr / es / pt-BR / ru / pl / ja / ko；
    /// 未覆盖的语言会注册英文兜底（见 Mod.OnLoad）。
    /// </summary>
    public class LocaleSSP : IDictionarySource
    {
        public enum Lang
        {
            EN,
            ZH_HANS,
            ZH_HANT,
            DE,
            FR,
            ES,
            PT_BR,
            RU,
            PL,
            JA,
            KO
        }

        private static readonly string[] Keys =
        {
            "Title", "Search", "Filters", "FiltersActive",
            "All", "Residential", "Commercial", "Industrial", "Office",
            "Matched", "Catalog", "Rows", "Hint",
            "FilterTitle", "Density", "Level", "Width", "Depth",
            "Low", "Medium", "High", "FilterNote",
            "MixedHousing", "Style", "European", "NorthAmerican",
            "LevelNote", "Signature",
            "Education", "Healthcare", "FireRescue", "PoliceAdmin",
            "Communications", "Transportation", "Parks", "Garbage",
            "LayoutOneRow", "LayoutTwoRows", "LayoutNote",
            "SearchShort",
            "LocateHint"
        };

        /// <summary>
        /// 各语言的词条，顺序必须与上面的 Keys 一一对应（第 n 个值就是第 n 个 key 的翻译）。
        /// 新增词条时：先在 Keys 末尾加 key，再在每个语言数组末尾按同样位置加翻译。
        /// 前端另有一份英文兜底表（ssp-panel.tsx 的 FALLBACK_EN），取不到字典时的显示文案，也要同步加。
        /// </summary>
        private static readonly Dictionary<Lang, string[]> Values = new Dictionary<Lang, string[]>
        {
            [Lang.EN] = new[]
            {
                "Static Scenery Buildings",
                "Search buildings (display or internal name)",
                "Filters",
                "Filters ●",
                "All",
                "Residential",
                "Commercial",
                "Industrial",
                "Office",
                "Matched {0} / {1} buildings",
                "Building catalog… {0} so far",
                "Scroll to browse (rows {0}-{1} of {2})",
                "Click an item to place. Left-click to keep placing, Esc to exit.",
                "Filters",
                "Density",
                "Level",
                "Width",
                "Depth",
                "Low",
                "Medium",
                "High",
                "Applies on top of the search box; closing this panel keeps the selection.",
                "Mixed Housing",
                "Style",
                "European",
                "North American",
                "Levels 2 and 4 look identical to 1 and 3, so they are not listed separately.",
                "Signature",
                "Education",
                "Healthcare",
                "Fire & Rescue",
                "Police & Admin",
                "Communications",
                "Transportation",
                "Parks",
                "Garbage",
                "1 row",
                "2 rows",
                "Switch between one and two rows of buildings in the panel.",
                "Search",
                "{0} placed on the map. Click to locate the next one."
                                                                                                                            },
            [Lang.ZH_HANS] = new[]
            {
                "静态造景建筑",
                "搜索建筑（原版名称或内部名）",
                "筛选",
                "筛选 ●",
                "全部",
                "住宅",
                "商业",
                "工业",
                "办公",
                "匹配 {0} / 共 {1} 个建筑",
                "目录生成中… 已 {0} 个",
                "滚轮/拖滚动条翻页（第 {0}-{1} 行 / 共 {2} 行）",
                "点击条目进入放置；左键连放，Esc 退出。地皮与装饰按原版随机生成。",
                "筛选",
                "密度",
                "等级",
                "面宽",
                "进深",
                "低密度",
                "中密度",
                "高密度",
                "与主面板搜索叠加生效；关闭筛选面板不影响已选条件。",
                "混合型住宅",
                "风格",
                "欧美",
                "北美",
                "2/4 级外观与 1/3 级相同，故不单列。",
                "标志性建筑",
                "教育",
                "医疗",
                "消防",
                "治安与行政",
                "通讯",
                "交通运输",
                "公园",
                "垃圾回收",
                "单行",
                "双行",
                "切换面板显示一行还是两行建筑。",
                "搜索",
                "地图上已放置 {0} 个，点击定位到下一栋"
                                                                                                                            },
            [Lang.ZH_HANT] = new[]
            {
                "靜態造景建築",
                "搜尋建築（原版名稱或內部名稱）",
                "篩選",
                "篩選 ●",
                "全部",
                "住宅",
                "商業",
                "工業",
                "辦公",
                "符合 {0} / 共 {1} 棟建築",
                "目錄產生中… 已 {0} 棟",
                "滾輪／拖曳捲軸翻頁（第 {0}-{1} 列 / 共 {2} 列）",
                "點選項目即可放置；左鍵連續放置，Esc 離開。地坪與裝飾依原版隨機產生。",
                "篩選",
                "密度",
                "等級",
                "面寬",
                "進深",
                "低密度",
                "中密度",
                "高密度",
                "與主面板搜尋疊加生效；關閉篩選面板不影響已選條件。",
                "混合型住宅",
                "風格",
                "歐美",
                "北美",
                "2/4 級外觀與 1/3 級相同，故不單列。",
                "標誌性建築",
                "教育",
                "醫療",
                "消防",
                "治安與行政",
                "通訊",
                "交通運輸",
                "公園",
                "垃圾回收",
                "單行",
                "雙行",
                "切換面板顯示一行還是兩行建築。",
                "搜尋",
                "地圖上已放置 {0} 個，點擊定位到下一棟"
                                                                                            },
            [Lang.DE] = new[]
            {
                "Statische Kulissen-Gebäude",
                "Gebäude suchen (Anzeige- oder interner Name)",
                "Filter",
                "Filter ●",
                "Alle",
                "Wohngebiet",
                "Gewerbe",
                "Industrie",
                "Büro",
                "Treffer {0} / {1} Gebäude",
                "Gebäudekatalog… bisher {0}",
                "Scrollen zum Blättern (Zeilen {0}-{1} von {2})",
                "Objekt anklicken zum Platzieren. Linksklick setzt weiter, Esc beendet.",
                "Filter",
                "Dichte",
                "Stufe",
                "Breite",
                "Tiefe",
                "Niedrig",
                "Mittel",
                "Hoch",
                "Wirkt zusätzlich zur Suche; Schließen behält die Auswahl.",
                "Gemischtwohnen",
                "Stil",
                "Europäisch",
                "Nordamerikanisch",
                "Stufe 2/4 sieht genauso aus wie 1/3 und wird daher nicht separat aufgeführt.",
                "Wahrzeichen",
                "Bildung",
                "Gesundheitswesen",
                "Feuerwehr",
                "Polizei & Verwaltung",
                "Postwesen",
                "Verkehr",
                "Parks",
                "Müllentsorgung",
                "1 Zeile",
                "2 Zeilen",
                "Im Panel zwischen einer und zwei Zeilen wechseln.",
                "Suche",
                "{0} auf der Karte platziert. Klicken, um das nächste zu finden."
                                                                                                                            },
            [Lang.FR] = new[]
            {
                "Bâtiments de décor statique",
                "Rechercher un bâtiment (nom affiché ou interne)",
                "Filtres",
                "Filtres ●",
                "Tous",
                "Résidentiel",
                "Commercial",
                "Industriel",
                "Bureaux",
                "Correspondances {0} / {1} bâtiments",
                "Catalogue de bâtiments… {0} pour l’instant",
                "Faites défiler pour parcourir (lignes {0}-{1} sur {2})",
                "Cliquez sur un élément pour le placer. Clic gauche pour continuer, Échap pour quitter.",
                "Filtres",
                "Densité",
                "Niveau",
                "Largeur",
                "Profondeur",
                "Faible",
                "Moyenne",
                "Élevée",
                "S’applique en plus de la recherche ; fermer ce panneau conserve la sélection.",
                "Logements mixtes",
                "Style",
                "Européen",
                "Nord-américain",
                "Les niveaux 2/4 sont identiques aux niveaux 1/3, ils ne sont donc pas listés séparément.",
                "Emblématique",
                "Éducation",
                "Santé",
                "Pompiers",
                "Police & Administration",
                "Communications",
                "Transports",
                "Parcs",
                "Déchets",
                "1 ligne",
                "2 lignes",
                "Choisir entre une ou deux lignes de bâtiments dans le panneau.",
                "Rechercher",
                "{0} bâtiments placés sur la carte. Cliquez pour localiser le suivant."
                                                                                                                            },
            [Lang.ES] = new[]
            {
                "Edificios de decorado estático",
                "Buscar edificios (nombre visible o interno)",
                "Filtros",
                "Filtros ●",
                "Todos",
                "Residencial",
                "Comercial",
                "Industrial",
                "Oficinas",
                "Coincidencias {0} / {1} edificios",
                "Catálogo de edificios… {0} hasta ahora",
                "Desplázate para navegar (filas {0}-{1} de {2})",
                "Haz clic en un elemento para colocarlo. Clic izquierdo para seguir, Esc para salir.",
                "Filtros",
                "Densidad",
                "Nivel",
                "Anchura",
                "Profundidad",
                "Baja",
                "Media",
                "Alta",
                "Se aplica junto a la búsqueda; cerrar este panel mantiene la selección.",
                "Vivienda mixta",
                "Estilo",
                "Europeo",
                "Norteamericano",
                "Los niveles 2/4 son idénticos a 1/3, por eso no se listan por separado.",
                "Emblemático",
                "Educación",
                "Sanidad",
                "Bomberos",
                "Policía y Administración",
                "Comunicaciones",
                "Transporte",
                "Parques",
                "Residuos",
                "1 fila",
                "2 filas",
                "Alternar entre una o dos filas de edificios en el panel.",
                "Buscar",
                "{0} colocados en el mapa. Haz clic para localizar el siguiente."
                                                                                                                            },
            [Lang.PT_BR] = new[]
            {
                "Edifícios de cenário estático",
                "Pesquisar edifícios (nome exibido ou interno)",
                "Filtros",
                "Filtros ●",
                "Todos",
                "Residencial",
                "Comercial",
                "Industrial",
                "Escritórios",
                "Correspondências {0} / {1} edifícios",
                "Catálogo de edifícios… {0} até agora",
                "Role para navegar (linhas {0}-{1} de {2})",
                "Clique em um item para posicionar. Clique esquerdo continua, Esc sai.",
                "Filtros",
                "Densidade",
                "Nível",
                "Largura",
                "Profundidade",
                "Baixa",
                "Média",
                "Alta",
                "Aplica-se junto à pesquisa; fechar este painel mantém a seleção.",
                "Habitação mista",
                "Estilo",
                "Europeu",
                "Norte-americano",
                "Os níveis 2/4 são idênticos aos 1/3, por isso não são listados separadamente.",
                "Emblemático",
                "Educação",
                "Saúde",
                "Bombeiros",
                "Polícia e Administração",
                "Comunicações",
                "Transporte",
                "Parques",
                "Lixo",
                "1 linha",
                "2 linhas",
                "Alternar entre uma ou duas linhas de construções no painel.",
                "Buscar",
                "{0} colocados no mapa. Clique para localizar o próximo."
                                                                                                                            },
            [Lang.RU] = new[]
            {
                "Статичные декоративные здания",
                "Поиск зданий (отображаемое или внутреннее имя)",
                "Фильтры",
                "Фильтры ●",
                "Все",
                "Жилая",
                "Коммерческая",
                "Промышленная",
                "Офисная",
                "Совпадений {0} / {1} зданий",
                "Каталог зданий… пока {0}",
                "Прокручивайте для просмотра (строки {0}-{1} из {2})",
                "Нажмите на элемент, чтобы разместить. ЛКМ — продолжать, Esc — выйти.",
                "Фильтры",
                "Плотность",
                "Уровень",
                "Ширина",
                "Глубина",
                "Низкая",
                "Средняя",
                "Высокая",
                "Действует вместе с поиском; закрытие панели сохраняет выбор.",
                "Смешанное жильё",
                "Стиль",
                "Европейский",
                "Североамериканский",
                "Уровни 2/4 выглядят так же, как 1/3, поэтому не указаны отдельно.",
                "Знаковое",
                "Образование",
                "Здравоохранение",
                "Пожарная охрана",
                "Полиция и администрация",
                "Связь",
                "Транспорт",
                "Парки",
                "Мусор",
                "1 строка",
                "2 строки",
                "Переключение между одним и двумя рядами зданий в панели.",
                "Поиск",
                "На карте размещено: {0}. Нажмите, чтобы перейти к следующему."
                                                                                                                            },
            [Lang.PL] = new[]
            {
                "Statyczne budynki dekoracyjne",
                "Szukaj budynków (nazwa wyświetlana lub wewnętrzna)",
                "Filtry",
                "Filtry ●",
                "Wszystkie",
                "Mieszkalne",
                "Komercyjne",
                "Przemysłowe",
                "Biurowe",
                "Dopasowania {0} / {1} budynków",
                "Katalog budynków… dotąd {0}",
                "Przewiń, aby przeglądać (wiersze {0}-{1} z {2})",
                "Kliknij element, aby go postawić. LPM — stawiaj dalej, Esc — wyjdź.",
                "Filtry",
                "Gęstość",
                "Poziom",
                "Szerokość",
                "Głębokość",
                "Niska",
                "Średnia",
                "Wysoka",
                "Działa razem z wyszukiwaniem; zamknięcie panelu zachowuje wybór.",
                "Zabudowa mieszana",
                "Styl",
                "Europejski",
                "Północnoamerykański",
                "Poziomy 2/4 wyglądają tak samo jak 1/3, dlatego nie są wymienione osobno.",
                "Charakterystyczne",
                "Edukacja",
                "Ochrona zdrowia",
                "Straż pożarna",
                "Policja i administracja",
                "Łączność",
                "Transport",
                "Parki",
                "Odpady",
                "1 wiersz",
                "2 wiersze",
                "Przełącz między jednym a dwoma wierszami budynków w panelu.",
                "Szukaj",
                "Umieszczono na mapie: {0}. Kliknij, aby przejść do następnego."
                                                                                                                            },
            [Lang.JA] = new[]
            {
                "静的景観ビル",
                "建物を検索（表示名または内部名）",
                "フィルター",
                "フィルター ●",
                "すべて",
                "住宅",
                "商業",
                "工業",
                "オフィス",
                "該当 {0} / 全 {1} 棟",
                "建物カタログ… 現在 {0} 件",
                "スクロールで閲覧（{0}-{1} 行 / 全 {2} 行）",
                "項目をクリックで設置。左クリックで連続設置、Esc で終了。",
                "フィルター",
                "密度",
                "レベル",
                "間口",
                "奥行き",
                "低密度",
                "中密度",
                "高密度",
                "検索と併用して適用されます。閉じても選択は保持されます。",
                "複合住宅",
                "スタイル",
                "ヨーロッパ",
                "北米",
                "レベル2/4は1/3と同じ外観のため、個別には表示されません。",
                "ランドマーク",
                "教育",
                "医療",
                "消防",
                "治安・行政",
                "通信",
                "交通",
                "公園",
                "ゴミ",
                "1行",
                "2行",
                "パネルの建物の表示を1行と2行で切り替えます。",
                "検索",
                "マップに {0} 件配置済み。クリックで次の場所へ移動"
                                                                                                                            },
            [Lang.KO] = new[]
            {
                "정적 조경 건물",
                "건물 검색(표시 이름 또는 내부 이름)",
                "필터",
                "필터 ●",
                "전체",
                "주거",
                "상업",
                "산업",
                "사무",
                "일치 {0} / 전체 {1}개 건물",
                "건물 목록… 현재 {0}개",
                "스크롤하여 탐색(행 {0}-{1} / 전체 {2})",
                "항목을 클릭하여 배치합니다. 좌클릭으로 계속 배치, Esc로 종료.",
                "필터",
                "밀도",
                "레벨",
                "너비",
                "깊이",
                "저밀도",
                "중밀도",
                "고밀도",
                "검색과 함께 적용됩니다. 패널을 닫아도 선택은 유지됩니다.",
                "복합 주거",
                "스타일",
                "유럽",
                "북미",
                "레벨 2/4는 1/3과 동일한 외관이므로 별도로 표시하지 않습니다.",
                "랜드마크",
                "교육",
                "의료",
                "소방",
                "치안·행정",
                "통신",
                "교통",
                "공원",
                "쓰레기",
                "1줄",
                "2줄",
                "패널에 건물을 한 줄 또는 두 줄로 표시하도록 전환합니다.",
                "검색",
                "지도에 {0}개 배치됨. 클릭하면 다음 위치로 이동"
                                                                                                                            },
        };

        private readonly Dictionary<string, string> m_Entries;

        public LocaleSSP(Lang lang)
        {
            m_Entries = new Dictionary<string, string>(Keys.Length);
            if (!Values.TryGetValue(lang, out var values) || values.Length != Keys.Length)
            {
                values = Values[Lang.EN];
            }

            for (int i = 0; i < Keys.Length; i++)
            {
                m_Entries["SSP.LABEL[" + Keys[i] + "]"] = values[i];
            }
        }

        /// <summary>该语言应注册到的 localeId 列表（含常见变体）。</summary>
        public static string[] LocaleIds(Lang lang)
        {
            switch (lang)
            {
                case Lang.ZH_HANS: return new[] { "zh", "zh-HANS", "zh-Hans", "zh-CN", "zh-SG" };
                case Lang.ZH_HANT: return new[] { "zh-HANT", "zh-Hant", "zh-TW", "zh-HK", "zh-MO" };
                case Lang.DE: return new[] { "de", "de-DE", "de-AT", "de-CH" };
                case Lang.FR: return new[] { "fr", "fr-FR", "fr-CA" };
                case Lang.ES: return new[] { "es", "es-ES", "es-MX", "es-419" };
                case Lang.PT_BR: return new[] { "pt", "pt-BR", "pt-PT" };
                case Lang.RU: return new[] { "ru", "ru-RU" };
                case Lang.PL: return new[] { "pl", "pl-PL" };
                case Lang.JA: return new[] { "ja", "ja-JP" };
                case Lang.KO: return new[] { "ko", "ko-KR" };
                default: return new[] { "en", "en-US", "en-GB", "en-UK" };
            }
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(
            IList<IDictionaryEntryError> errors,
            Dictionary<string, int> indexCounts)
        {
            return m_Entries;
        }

        public void Unload()
        {
        }
    }
}
