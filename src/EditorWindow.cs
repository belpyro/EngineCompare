using System;
using System.Collections.Generic;
using System.Linq;
using KSP.UI.Screens;
using UnityEngine;

namespace EngineCompare
{
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public sealed class EditorWindow : MonoBehaviour
    {
        private const string LockName = "EngineCompareWindow";
        private const int ColumnWidth = 174;
        private const int LabelWidth = 180;
        private const int RowHeight = 42;
        private const int HeaderHeight = 88;
        private const int CatalogRowHeight = 46;
        private static EditorWindow instance;
        private readonly Comparison comparison = new Comparison();
        private readonly EngineReader reader = new EngineReader();
        private readonly List<Engine> catalog = new List<Engine>();
        private ApplicationLauncherButton launcher;
        private Texture2D icon;
        private Rect window = new Rect(0, 0, 785, 655);
        private bool visible, hiddenByGame, catalogOpen, windowPositioned, hasLock;
        private Vector2 tableScroll, catalogScroll;
        private string query = "", notice = "";
        private Action deferred;
        private GUISkin styleSkin;
        private GUIStyle cellStyle, nameStyle, goodStyle, badStyle;

        internal static void AddPart(Part part)
        {
            if (instance != null && part != null) instance.AddPlacedPart(part);
        }

        private void Awake()
        {
            instance = this;
            GameEvents.onGUIApplicationLauncherReady.Add(CreateButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(RemoveButton);
            GameEvents.onHideUI.Add(HideGameUI);
            GameEvents.onShowUI.Add(ShowGameUI);
            Debug.Log("[EngineCompare] VAB editor initialized.");
        }

        private void Start() => CreateButton();

        private void CreateButton()
        {
            if (launcher != null || ApplicationLauncher.Instance == null || !ApplicationLauncher.Ready) return;
            if (icon == null) icon = CreateIcon();
            launcher = ApplicationLauncher.Instance.AddModApplication(Open, Close, null, null, null, null,
                ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.SPH, icon);
            if (visible && launcher != null) launcher.SetTrue(false);
        }

        private void RemoveButton()
        {
            if (launcher != null && ApplicationLauncher.Instance != null)
                ApplicationLauncher.Instance.RemoveModApplication(launcher);
            launcher = null;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
            GameEvents.onGUIApplicationLauncherReady.Remove(CreateButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(RemoveButton);
            GameEvents.onHideUI.Remove(HideGameUI);
            GameEvents.onShowUI.Remove(ShowGameUI);
            SetEditorLock(false);
            RemoveButton();
            if (icon != null) Destroy(icon);
        }

        private void Open() => visible = true;

        private void Close()
        {
            visible = false;
            SetEditorLock(false);
        }

        private void CloseFromWindow()
        {
            Close();
            if (launcher != null) launcher.SetFalse(false);
        }

        private void HideGameUI()
        {
            hiddenByGame = true;
            SetEditorLock(false);
        }

        private void ShowGameUI() => hiddenByGame = false;

        private void Update()
        {
            if (visible && !hiddenByGame)
            {
                var mouse = Input.mousePosition;
                SetEditorLock(window.Contains(new Vector2(mouse.x, Screen.height - mouse.y)));
            }
        }

        private void SetEditorLock(bool locked)
        {
            if (hasLock == locked) return;
            hasLock = locked;
            if (locked) InputLockManager.SetControlLock(ControlTypes.EDITOR_LOCK, LockName);
            else InputLockManager.RemoveControlLock(LockName);
        }

        private void AddPlacedPart(Part part)
        {
            try
            {
                var engines = reader.FromVessel(part).ToArray();
                foreach (var engine in engines) comparison.Add(engine);
                notice = engines.Length == 0 ? "У этой детали нет поддерживаемых двигателей." : "";
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[EngineCompare] Unable to read vessel engine: " + ex);
                notice = "Не удалось прочитать двигатель. Подробности в KSP.log.";
            }
            catalogOpen = false;
            Open();
            if (launcher != null) launcher.SetTrue(false);
        }

        private void OpenCatalog()
        {
            catalog.Clear();
            try
            {
                catalog.AddRange(reader.Catalog().OrderBy(engine => engine.Title, StringComparer.CurrentCultureIgnoreCase)
                    .ThenBy(engine => engine.Detail, StringComparer.CurrentCultureIgnoreCase));
                notice = "";
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[EngineCompare] Unable to read engine catalog: " + ex);
                notice = "Не удалось прочитать каталог. Подробности в KSP.log.";
            }
            catalogScroll = Vector2.zero;
            catalogOpen = true;
        }

        private void OnGUI()
        {
            if (!visible || hiddenByGame) return;
            var previous = GUI.skin;
            try
            {
                // HUDReplacer skins the shared KSP IMGUI textures used by ZTheme.
                if (HighLogic.Skin != null) GUI.skin = HighLogic.Skin;
                PrepareStyles();
                window.width = Mathf.Min(785, Screen.width - 20);
                window.height = Mathf.Min(655, Screen.height - 40);
                if (!windowPositioned)
                {
                    window.x = (Screen.width - window.width) / 2;
                    window.y = (Screen.height - window.height) / 2;
                    windowPositioned = true;
                }
                window = Clamp(GUILayout.Window(GetInstanceID(), Clamp(window), DrawWindow, "Сравнение двигателей",
                    GUILayout.Width(window.width), GUILayout.Height(window.height)));
                var action = deferred;
                deferred = null;
                action?.Invoke();
            }
            finally
            {
                GUI.skin = previous;
            }
        }

        private static Rect Clamp(Rect rect)
        {
            rect.x = Mathf.Clamp(rect.x, 0, Mathf.Max(0, Screen.width - rect.width));
            rect.y = Mathf.Clamp(rect.y, 0, Mathf.Max(0, Screen.height - rect.height));
            return rect;
        }

        private void PrepareStyles()
        {
            if (styleSkin == GUI.skin && cellStyle != null) return;
            styleSkin = GUI.skin;
            cellStyle = new GUIStyle(styleSkin.label) { wordWrap = true, alignment = TextAnchor.MiddleLeft };
            nameStyle = new GUIStyle(cellStyle) { fontStyle = FontStyle.Bold };
            goodStyle = new GUIStyle(cellStyle);
            badStyle = new GUIStyle(cellStyle);
            goodStyle.normal.textColor = new Color(0.56f, 0.90f, 0.65f);
            badStyle.normal.textColor = new Color(1.00f, 0.63f, 0.60f);
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(catalogOpen ? "← К сравнению" : "+ Из каталога", GUILayout.Width(144)))
                deferred = catalogOpen ? (Action)(() => { catalogOpen = false; notice = ""; }) : OpenCatalog;
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Закрыть", GUILayout.Width(85))) deferred = CloseFromWindow;
            GUILayout.EndHorizontal();
            GUILayout.Space(4);

            if (catalogOpen) DrawCatalog();
            else DrawTable();
            if (notice.Length > 0) GUILayout.Label(notice, cellStyle);
            GUI.DragWindow(new Rect(0, 0, window.width, 22));
        }

        private void DrawCatalog()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Поиск", GUILayout.Width(52));
            string search = GUILayout.TextField(query, 100);
            if (search != query)
                deferred = () => { query = search; catalogScroll = Vector2.zero; };
            GUILayout.EndHorizontal();

            var area = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            string searchTerm = query.Trim();
            var matches = catalog.Where(engine => Matches(engine.Title, searchTerm) || Matches(engine.Detail, searchTerm)).ToArray();
            if (matches.Length == 0)
            {
                GUI.Label(new Rect(area.x, area.y, area.width, 30), "Двигатели не найдены.", cellStyle);
                return;
            }

            var scrollbarWidth = Mathf.Max(18, GUI.skin.verticalScrollbar.fixedWidth + 4);
            var content = new Rect(0, 0, Mathf.Max(0, area.width - scrollbarWidth), matches.Length * CatalogRowHeight);
            catalogScroll = GUI.BeginScrollView(area, catalogScroll, content);
            int first = Mathf.Clamp(Mathf.FloorToInt(catalogScroll.y / CatalogRowHeight), 0, matches.Length);
            int end = Mathf.Min(matches.Length, first + Mathf.CeilToInt(area.height / CatalogRowHeight) + 1);
            for (int i = first; i < end; i++) DrawCatalogRow(matches[i], i * CatalogRowHeight, content.width);
            GUI.EndScrollView();
        }

        private void DrawCatalogRow(Engine engine, float y, float width)
        {
            GUI.Box(new Rect(0, y, width, CatalogRowHeight - 2), GUIContent.none);
            GUI.Label(new Rect(8, y + 1, width - 120, 21), engine.Title, nameStyle);
            GUI.Label(new Rect(8, y + 22, width - 120, 20), engine.Detail, cellStyle);
            bool enabled = GUI.enabled;
            bool selected = comparison.Contains(engine.Key);
            GUI.enabled = enabled && !selected;
            if (GUI.Button(new Rect(width - 108, y + 8, 102, 26), selected ? "Добавлен" : "+ Добавить"))
                deferred = () => { comparison.Add(engine); notice = ""; };
            GUI.enabled = enabled;
        }

        private static bool Matches(string value, string term) => value?.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0;

        private void DrawTable()
        {
            if (comparison.Baseline == null)
            {
                GUILayout.Label("Добавьте двигатель из каталога или выберите «Добавить к сравнению» в меню детали на ракете.", cellStyle);
                GUILayout.FlexibleSpace();
                return;
            }

            var area = GUILayoutUtility.GetRect(0f, 0f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float labelWidth = Mathf.Min(LabelWidth, area.width * 0.34f);
            var scrollArea = new Rect(area.x + labelWidth, area.y, area.width - labelWidth, area.height);
            var content = new Rect(0, 0, comparison.Engines.Count * ColumnWidth, HeaderHeight + Metric.Table.Length * RowHeight);
            tableScroll = GUI.BeginScrollView(scrollArea, tableScroll, content);
            for (int i = 0; i < comparison.Engines.Count; i++) DrawColumn(comparison.Engines[i], i * ColumnWidth);
            GUI.EndScrollView();

            GUI.BeginGroup(new Rect(area.x, area.y, labelWidth, area.height));
            GUI.Label(new Rect(5, -tableScroll.y, labelWidth - 9, HeaderHeight), "Параметр", nameStyle);
            for (int i = 0; i < Metric.Table.Length; i++)
                GUI.Label(new Rect(5, HeaderHeight + i * RowHeight - tableScroll.y, labelWidth - 9, RowHeight),
                    Metric.Table[i].Label, cellStyle);
            GUI.EndGroup();
            GUILayout.Label("Δ относительно " + comparison.Baseline.Title, cellStyle);
        }

        private void DrawColumn(Engine engine, float x)
        {
            bool baseline = comparison.Baseline == engine;
            GUI.Box(new Rect(x + 2, 0, ColumnWidth - 4, HeaderHeight - 4), GUIContent.none);
            GUI.Label(new Rect(x + 8, 2, ColumnWidth - 16, 29), engine.Title, nameStyle);
            GUI.Label(new Rect(x + 8, 30, ColumnWidth - 16, 25), engine.Detail, cellStyle);
            var baseRect = new Rect(x + 8, 57, 124, 23);
            if (baseline) GUI.Label(baseRect, "База", nameStyle);
            else if (GUI.Button(baseRect, "За базу")) deferred = () => comparison.SetBaseline(engine);
            if (GUI.Button(new Rect(x + 136, 57, 30, 23), new GUIContent("×", "Убрать " + engine.Title)))
                deferred = () => comparison.Remove(engine);

            for (int i = 0; i < Metric.Table.Length; i++)
            {
                var metric = Metric.Table[i];
                string value = metric.Value(engine);
                string delta = metric.Delta(engine, comparison.Baseline, out bool favorable);
                float y = HeaderHeight + i * RowHeight;
                GUI.Label(new Rect(x + 8, y, ColumnWidth - 16, delta.Length == 0 ? RowHeight : 21), value, cellStyle);
                if (delta.Length > 0) GUI.Label(new Rect(x + 8, y + 20, ColumnWidth - 16, 21),
                    delta, favorable ? goodStyle : badStyle);
            }
        }

        private static Texture2D CreateIcon()
        {
            const int size = 38;
            var texture = new Texture2D(size, size, TextureFormat.ARGB32, false);
            texture.name = "EngineCompareToolbar";
            var pixels = new Color32[size * size];
            var ink = new Color32(231, 241, 247, 255);
            for (int y = 8; y < 30; y++)
            for (int x = 7; x < 31; x++)
            {
                if ((y < 11 && x < 31) || (x >= 10 && x <= 16 && y <= 22) || (x >= 22 && x <= 28))
                    pixels[y * size + x] = ink;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }
    }

    public sealed class EngineComparePart : PartModule
    {
        [KSPEvent(guiActive = false, guiActiveEditor = true, guiName = "Добавить к сравнению")]
        public void CompareEngine()
        {
            if (HighLogic.LoadedSceneIsEditor) EditorWindow.AddPart(part);
        }
    }
}
