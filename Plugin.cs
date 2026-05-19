using System;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[assembly: AssemblyTitle(ItemSpawnerPlugin.PluginName)]
[assembly: AssemblyProduct(ItemSpawnerPlugin.PluginName)]
[assembly: AssemblyCompany(ItemSpawnerPlugin.PluginAuthor)]
[assembly: AssemblyCopyright("Copyright (c) 2026 Aakber (小叶子)")]
[assembly: AssemblyVersion(ItemSpawnerPlugin.PluginVersion)]
[assembly: AssemblyFileVersion(ItemSpawnerPlugin.PluginVersion)]

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class ItemSpawnerPlugin : BaseUnityPlugin
{
    public const string PluginGuid = "casualtiesunknown.item-spawner";
    public const string PluginName = "Item Spawner";
    public const string PluginVersion = "1.0.1";
    public const string PluginAuthor = "Aakber (小叶子)";

    public enum SpawnMode
    {
        AutoPickup = 0,
        GroundAtPlayer = 1,
        AtMouse = 2,
    }

    public enum UiLanguageMode
    {
        Auto = 0,
        ZhHans = 1,
        English = 2,
    }

    internal static ConfigEntry<KeyCode> ToggleKey = null!;
    internal static ConfigEntry<KeyboardShortcut> ToggleShortcut = null!;
    internal static ConfigEntry<float> DefaultDurability = null!;
    internal static ConfigEntry<int> DefaultQuantity = null!;
    internal static ConfigEntry<SpawnMode> DefaultMode = null!;
    internal static ConfigEntry<string> FavoriteItemIds = null!;
    internal static ConfigEntry<UiLanguageMode> UiLanguage = null!;
    internal static ConfigEntry<bool> MousePassthrough = null!;
    internal static ConfigEntry<bool> CloseOnEscape = null!;
    internal static ConfigEntry<int> PanelWidth = null!;
    internal static ConfigEntry<int> PanelHeight = null!;
    internal static ConfigEntry<float> PanelScale = null!;

    internal static ItemSpawnerPlugin Instance = null!;
    internal static ManualLogSourceShim LoggerShim = null!;
    private static int _lastHotkeyHandledFrame = -1;
    internal static bool LoggedHandleInputHook;
    internal static bool LoggedGlobalDarkUpdateHook;
    private static HotkeyListener? _hotkeyListener;
    private static SpawnerUI? _staticUi;

    private Harmony? _harmony;
    private bool _loggedUpdateListener;
    private bool _loggedOnGuiListener;

    private void Awake()
    {
        Instance = this;
        LoggerShim = new ManualLogSourceShim(Logger);
        UnityEngine.Object.DontDestroyOnLoad(gameObject);
        Logger.LogInfo("[diag] Marked plugin GameObject as DontDestroyOnLoad.");

        ToggleKey = Config.Bind("Hotkey", "ToggleKey", KeyCode.I,
            "Legacy fallback key used to open/close the spawner panel.");
        ToggleShortcut = Config.Bind("Hotkey", "ToggleShortcut",
            new KeyboardShortcut(KeyCode.I, KeyCode.LeftControl),
            "Hotkey that opens/closes the spawner panel (default Ctrl+I). BepInEx recommends using KeyboardShortcut and checking IsDown() in Update.");
        DefaultDurability = Config.Bind("Spawn", "DefaultDurability", 1.0f,
            "Initial condition for spawned items (0.0 - 1.0).");
        DefaultQuantity = Config.Bind("Spawn", "DefaultQuantity", 1,
            "Default number of copies spawned per click.");
        DefaultMode = Config.Bind("Spawn", "DefaultMode", SpawnMode.AutoPickup,
            "AutoPickup tries to slot the item into your inventory. GroundAtPlayer drops it at your feet. AtMouse places it at the mouse-cursor world position.");
        FavoriteItemIds = Config.Bind("Favorites", "FavoriteItemIds", string.Empty,
            "Favorited item ids, persisted as a | delimited list.");
        UiLanguage = Config.Bind("UI", "Language", UiLanguageMode.Auto,
            "Language used by the item spawner UI. Auto follows the game's selected language.");
        MousePassthrough = Config.Bind("UI", "MousePassthrough", false,
            "When enabled, player controls keep working while the spawner panel is open.");
        CloseOnEscape = Config.Bind("Hotkey", "CloseOnEscape", true,
            "Pressing Escape while the panel is open also closes it.");
        PanelWidth = Config.Bind("Layout", "PanelWidth", 1080,
            "Spawner panel width in design pixels (the canvas scales with the screen).");
        PanelHeight = Config.Bind("Layout", "PanelHeight", 720,
            "Spawner panel height in design pixels.");
        PanelScale = Config.Bind("Layout", "PanelScale", 1.0f,
            "Spawner panel scale multiplier. The in-panel settings slider clamps this to 0.75 - 1.35.");

        _harmony = new Harmony(PluginGuid);
        _harmony.PatchAll(typeof(ItemSpawnerPlugin).Assembly);
        EnsureHotkeyListener();
        Logger.LogInfo($"{PluginName} {PluginVersion} loaded; hotkey = {GetToggleBindingLabel()}");
    }

    private void OnEnable()
    {
        Logger.LogInfo("[diag] Plugin OnEnable fired.");
    }

    private void Start()
    {
        Logger.LogInfo("[diag] Plugin Start fired.");
    }

    private void OnDisable()
    {
        Logger.LogInfo("[diag] Plugin OnDisable fired.");
    }

    private void OnDestroy()
    {
        Logger.LogInfo("[diag] Plugin OnDestroy fired.");
        Instance = null!;
    }

    private void Update()
    {
        if (!_loggedUpdateListener)
        {
            _loggedUpdateListener = true;
            Logger.LogInfo("[diag] Update hotkey listener active.");
        }

        HandleRuntimeHotkeys("Update");
    }

    private void OnGUI()
    {
        if (!_loggedOnGuiListener)
        {
            _loggedOnGuiListener = true;
            Logger.LogInfo("[diag] OnGUI hotkey listener active.");
        }

        HandleGuiHotkeys(Event.current, "Plugin.OnGUI");
    }

    internal static void HandleRuntimeHotkeys(string source)
    {
        if (Time.frameCount == _lastHotkeyHandledFrame)
        {
            return;
        }

        if (SpawnerUI.IsOpen)
        {
            if (IsTogglePressed())
            {
                _lastHotkeyHandledFrame = Time.frameCount;
                LoggerShim.Info($"[diag] Hotkey {GetToggleBindingLabel()} detected in {source}, closing panel");
                ClosePanelStatic();
                return;
            }

            if (CloseOnEscape.Value && Input.GetKeyDown(KeyCode.Escape))
            {
                _lastHotkeyHandledFrame = Time.frameCount;
                LoggerShim.Info($"[diag] Escape detected in {source}, closing panel");
                ClosePanelStatic();
            }

            return;
        }

        if (IsTogglePressed())
        {
            _lastHotkeyHandledFrame = Time.frameCount;
            LoggerShim.Info($"[diag] Hotkey {GetToggleBindingLabel()} detected in {source}, opening panel");
            OpenPanelStatic();
        }
    }

    internal static void HandleGuiHotkeys(Event? current, string source)
    {
        if (current == null || current.type != EventType.KeyDown)
        {
            return;
        }

        if (Time.frameCount == _lastHotkeyHandledFrame)
        {
            return;
        }

        if (!IsGuiTogglePressed(current))
        {
            return;
        }

        _lastHotkeyHandledFrame = Time.frameCount;
        if (SpawnerUI.IsOpen)
        {
            LoggerShim.Info($"[diag] Hotkey {GetToggleBindingLabel()} detected in {source}, closing panel");
            ClosePanelStatic();
        }
        else
        {
            LoggerShim.Info($"[diag] Hotkey {GetToggleBindingLabel()} detected in {source}, opening panel");
            OpenPanelStatic();
        }
        current.Use();
    }

    internal static string GetToggleBindingLabel()
    {
        if (ToggleShortcut.Value.MainKey != KeyCode.None)
        {
            return ToggleShortcut.Value.Serialize();
        }

        return ToggleKey.Value == KeyCode.None ? "Ctrl+<unbound>" : $"Ctrl+{ToggleKey.Value}";
    }

    private static void OpenPanelStatic()
    {
        try
        {
            if (_staticUi == null)
            {
                LoggerShim.Info("[diag] First open — building SpawnerUI…");
                _staticUi = SpawnerUI.Create();
                LoggerShim.Info("[diag] SpawnerUI built successfully.");
            }
            _staticUi.Open();
            LoggerShim.Info($"[diag] Panel opened. IsOpen={SpawnerUI.IsOpen}");
        }
        catch (Exception ex)
        {
            LoggerShim.Err($"[diag] OpenPanel threw: {ex}");
        }
    }

    private static void ClosePanelStatic()
    {
        try
        {
            if (_staticUi == null)
            {
                return;
            }

            _staticUi.Close();
            LoggerShim.Info($"[diag] Panel closed. IsOpen={SpawnerUI.IsOpen}");
        }
        catch (Exception ex)
        {
            LoggerShim.Err($"[diag] ClosePanel threw: {ex}");
        }
    }

    internal static void RebuildPanelStatic(bool reopen, bool showSettings)
    {
        try
        {
            if (_staticUi != null)
            {
                _staticUi.Destroy();
                _staticUi = null;
            }

            _staticUi = SpawnerUI.Create();
            if (reopen)
            {
                _staticUi.Open();
                if (showSettings)
                {
                    _staticUi.ShowSettingsPage(true);
                }
            }
        }
        catch (Exception ex)
        {
            LoggerShim.Err($"[diag] RebuildPanel threw: {ex}");
        }
    }

    internal static bool IsMousePassthroughEnabled()
    {
        try { return MousePassthrough.Value; }
        catch { return false; }
    }

    internal static void SaveConfigSafe()
    {
        try { Instance?.Config?.Save(); }
        catch (Exception ex) { LoggerShim?.Warn($"Config.Save skipped: {ex.Message}"); }
    }

    private void EnsureHotkeyListener()
    {
        if (_hotkeyListener != null)
        {
            return;
        }

        GameObject go = new("ItemSpawner.HotkeyListener");
        UnityEngine.Object.DontDestroyOnLoad(go);
        _hotkeyListener = go.AddComponent<HotkeyListener>();
        Logger.LogInfo("[diag] Created standalone hotkey listener GameObject.");
    }

    private static bool IsTogglePressed()
    {
        if (ToggleShortcut.Value.MainKey != KeyCode.None)
        {
            if (ToggleShortcut.Value.IsDown())
            {
                return true;
            }

            if (UsesSingleCtrlModifier(ToggleShortcut.Value))
            {
                return Input.GetKeyDown(ToggleShortcut.Value.MainKey)
                    && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
            }
        }

        return ToggleKey.Value != KeyCode.None
            && Input.GetKeyDown(ToggleKey.Value);
    }

    private static bool IsGuiTogglePressed(Event current)
    {
        KeyCode mainKey = ToggleShortcut.Value.MainKey != KeyCode.None
            ? ToggleShortcut.Value.MainKey
            : ToggleKey.Value;
        if (mainKey == KeyCode.None || current.keyCode != mainKey)
        {
            return false;
        }

        if (ToggleShortcut.Value.MainKey == KeyCode.None)
        {
            return current.control;
        }

        KeyCode[] modifiers = ToggleShortcut.Value.Modifiers.ToArray();
        if (modifiers.Length == 0)
        {
            return !current.control && !current.alt && !current.shift;
        }

        if (UsesSingleCtrlModifier(ToggleShortcut.Value))
        {
            return current.control && !current.alt && !current.shift;
        }

        bool needsCtrl = modifiers.Contains(KeyCode.LeftControl) || modifiers.Contains(KeyCode.RightControl);
        bool needsAlt = modifiers.Contains(KeyCode.LeftAlt) || modifiers.Contains(KeyCode.RightAlt) || modifiers.Contains(KeyCode.AltGr);
        bool needsShift = modifiers.Contains(KeyCode.LeftShift) || modifiers.Contains(KeyCode.RightShift);
        return current.control == needsCtrl
            && current.alt == needsAlt
            && current.shift == needsShift;
    }

    private static bool UsesSingleCtrlModifier(KeyboardShortcut shortcut)
    {
        KeyCode[] modifiers = shortcut.Modifiers.ToArray();
        return modifiers.Length == 1
            && (modifiers[0] == KeyCode.LeftControl || modifiers[0] == KeyCode.RightControl);
    }
}

internal sealed class HotkeyListener : MonoBehaviour
{
    private bool _loggedUpdate;
    private bool _loggedOnGui;

    private void Awake()
    {
        ItemSpawnerPlugin.LoggerShim.Info("[diag] HotkeyListener Awake fired.");
    }

    private void OnEnable()
    {
        ItemSpawnerPlugin.LoggerShim.Info("[diag] HotkeyListener OnEnable fired.");
    }

    private void Start()
    {
        ItemSpawnerPlugin.LoggerShim.Info("[diag] HotkeyListener Start fired.");
    }

    private void Update()
    {
        if (!_loggedUpdate)
        {
            _loggedUpdate = true;
            ItemSpawnerPlugin.LoggerShim.Info("[diag] HotkeyListener Update active.");
        }

        ItemSpawnerPlugin.HandleRuntimeHotkeys("HotkeyListener.Update");
    }

    private void OnGUI()
    {
        if (!_loggedOnGui)
        {
            _loggedOnGui = true;
            ItemSpawnerPlugin.LoggerShim.Info("[diag] HotkeyListener OnGUI active.");
        }

        ItemSpawnerPlugin.HandleGuiHotkeys(Event.current, "HotkeyListener.OnGUI");
    }
}

// Light wrapper so other classes can log without holding a BaseUnityPlugin ref.
internal sealed class ManualLogSourceShim
{
    private readonly BepInEx.Logging.ManualLogSource _inner;
    public ManualLogSourceShim(BepInEx.Logging.ManualLogSource inner) { _inner = inner; }
    public void Info(string msg) => _inner.LogInfo(msg);
    public void Warn(string msg) => _inner.LogWarning(msg);
    public void Err(string msg) => _inner.LogError(msg);
}

// -----------------------------------------------------------------------------
// Input blockers - keep game gameplay paused while the panel is open.
// -----------------------------------------------------------------------------

[HarmonyPatch(typeof(PlayerCamera), "HandleInput")]
internal static class BlockHandleInputPatch
{
    private static bool Prefix()
    {
        if (!ItemSpawnerPlugin.LoggedHandleInputHook)
        {
            ItemSpawnerPlugin.LoggedHandleInputHook = true;
            ItemSpawnerPlugin.LoggerShim.Info("[diag] PlayerCamera.HandleInput hook active.");
        }

        ItemSpawnerPlugin.HandleRuntimeHotkeys("HandleInput");
        return !SpawnerUI.BlockGameMouseInput();
    }
}

[HarmonyPatch(typeof(GlobalDark), "Update")]
internal static class GlobalDarkUpdateHotkeyPatch
{
    private static void Postfix()
    {
        if (!ItemSpawnerPlugin.LoggedGlobalDarkUpdateHook)
        {
            ItemSpawnerPlugin.LoggedGlobalDarkUpdateHook = true;
            ItemSpawnerPlugin.LoggerShim.Info("[diag] GlobalDark.Update hook active.");
        }

        ItemSpawnerPlugin.HandleRuntimeHotkeys("GlobalDark.Update");
    }
}

[HarmonyPatch(typeof(PlayerCamera), "HandleAttacks")]
internal static class BlockHandleAttacksPatch
{
    private static bool Prefix() => !SpawnerUI.BlockGameMouseInput();
}

[HarmonyPatch(typeof(PlayerCamera), "HandleMouseOver")]
internal static class BlockHandleMouseOverPatch
{
    private static bool Prefix() => !SpawnerUI.BlockGameMouseInput();
}

[HarmonyPatch(typeof(PlayerCamera), "HandleDragging")]
internal static class BlockHandleDraggingPatch
{
    private static bool Prefix() => !SpawnerUI.BlockGameMouseInput();
}

// -----------------------------------------------------------------------------
// SpawnerUI - owns the runtime-built UGUI panel.
// -----------------------------------------------------------------------------

internal sealed class SpawnerUI
{
    public static bool IsOpen { get; private set; }

    private static readonly Dictionary<string, (string Zh, string En)> CategoryLabels = new()
    {
        { "medical", ("医疗", "Medical") },
        { "drug", ("药品", "Drugs") },
        { "tool", ("工具", "Tools") },
        { "container", ("容器", "Containers") },
        { "utility", ("实用", "Utility") },
        { "water", ("水", "Water") },
        { "food", ("食物", "Food") },
        { "custom", ("其他", "Other") },
        { "trash", ("杂物", "Junk") },
    };

    private static readonly Dictionary<string, Color> CategoryBadgeColors = new()
    {
        { "medical", new Color(0.85f, 0.35f, 0.35f, 1f) },   // red-ish
        { "drug", new Color(0.75f, 0.45f, 0.85f, 1f) },      // purple
        { "tool", new Color(0.60f, 0.60f, 0.65f, 1f) },      // grey
        { "container", new Color(0.30f, 0.55f, 0.85f, 1f) }, // blue
        { "utility", new Color(0.50f, 0.65f, 0.40f, 1f) },   // olive
        { "water", new Color(0.30f, 0.70f, 0.85f, 1f) },     // cyan
        { "food", new Color(0.95f, 0.65f, 0.30f, 1f) },      // orange
        { "custom", new Color(0.45f, 0.45f, 0.50f, 1f) },    // dark grey
        { "trash", new Color(0.40f, 0.35f, 0.25f, 1f) },     // brown
    };

    private static readonly Color BackdropColor = new(0f, 0f, 0f, 0.18f);
    private static readonly Color PanelColor = new(0.05f, 0.05f, 0.08f, 0.62f);
    private static readonly Color HeaderColor = new(0.05f, 0.05f, 0.08f, 0.58f);
    private static readonly Color SideColor = new(0.05f, 0.05f, 0.08f, 0.58f);
    private static readonly Color ScrollPanelColor = new(0.05f, 0.05f, 0.08f, 0.54f);
    private static readonly Color RowEvenColor = new(0.12f, 0.12f, 0.14f, 0.92f);
    private static readonly Color RowOddColor = new(0.16f, 0.16f, 0.20f, 0.92f);
    private static readonly Color RowHoverColor = new(0.25f, 0.40f, 0.55f, 0.92f);
    private static readonly Color AccentColor = new(0.30f, 0.65f, 0.95f, 1f);
    private static readonly Color BadgeColor = new(0.20f, 0.45f, 0.65f, 1f);
    private static readonly Color BadgeTextColor = new(0.9f, 0.95f, 1f, 1f);
    private static readonly Color BodyTextColor = new(0.92f, 0.92f, 0.94f, 1f);
    private static readonly Color SubTextColor = new(0.60f, 0.60f, 0.65f, 1f);

    private static TMP_FontAsset? _cachedFont;

    private readonly GameObject _root;
    private readonly Canvas _canvas;
    private readonly RectTransform _panelRect;
    private readonly TMP_InputField _searchInput;
    private readonly GameObject _listView;
    private readonly GameObject _settingsView;
    private readonly RectTransform _scrollContent;
    private readonly TMP_InputField _quantityInput;
    private readonly Slider _durabilitySlider;
    private readonly TextMeshProUGUI _durabilityReadout;
    private readonly TextMeshProUGUI _statusText;
    private readonly List<Button> _categoryButtons = new();
    private Image? _backdropImage;
    private Button? _settingsButton;
    private Button? _languageAutoButton;
    private Button? _languageZhButton;
    private Button? _languageEnglishButton;
    private Button? _mousePassthroughButton;
    private TextMeshProUGUI? _mousePassthroughValue;
    private TextMeshProUGUI? _scaleReadout;

    private readonly List<ItemEntry> _allItems = new();
    private readonly List<GameObject> _rowObjects = new();
    private readonly HashSet<string> _favoriteIds = new(StringComparer.Ordinal);
    private string _activeCategory = "all";
    private string _searchTerm = string.Empty;
    private bool _settingsOpen;

    private const string FavoritesCategoryKey = "favorites";

    private sealed class SettingsViewParts
    {
        public GameObject Root = null!;
        public Button LanguageAutoButton = null!;
        public Button LanguageZhButton = null!;
        public Button LanguageEnglishButton = null!;
        public Button MousePassthroughButton = null!;
        public TextMeshProUGUI MousePassthroughValue = null!;
        public Slider ScaleSlider = null!;
        public TextMeshProUGUI ScaleReadout = null!;
        public TextMeshProUGUI Title = null!;
        public TextMeshProUGUI LanguageLabel = null!;
        public TextMeshProUGUI MousePassthroughLabel = null!;
        public TextMeshProUGUI ScaleLabel = null!;
        public TextMeshProUGUI AboutTitle = null!;
        public TextMeshProUGUI AboutText = null!;
    }

    private sealed class SettingsViewBinding : MonoBehaviour
    {
        private SettingsViewParts _parts = null!;

        public void Bind(SettingsViewParts parts)
        {
            _parts = parts;
            RefreshText();
        }

        public void RefreshText()
        {
            if (_parts == null) return;

            _parts.Title.text = T("设置", "Settings");
            _parts.LanguageLabel.text = T("语言设置", "Language");
            _parts.MousePassthroughLabel.text = T("穿透", "Passthrough");
            _parts.ScaleLabel.text = T("页面尺寸缩放比例", "Panel Scale");
            _parts.AboutTitle.text = T("关于", "About");
            _parts.AboutText.text = T(
                $"物品生成器 v{ItemSpawnerPlugin.PluginVersion}\nGUID: {ItemSpawnerPlugin.PluginGuid}\n作者: {ItemSpawnerPlugin.PluginAuthor}\n热键: {ItemSpawnerPlugin.GetToggleBindingLabel()}",
                $"{ItemSpawnerPlugin.PluginName} v{ItemSpawnerPlugin.PluginVersion}\nGUID: {ItemSpawnerPlugin.PluginGuid}\nAuthor: {ItemSpawnerPlugin.PluginAuthor}\nHotkey: {ItemSpawnerPlugin.GetToggleBindingLabel()}");

            SetButtonLabel(_parts.LanguageAutoButton, T("跟随游戏", "Auto"));
            SetButtonLabel(_parts.LanguageZhButton, T("中文", "ZH"));
            SetButtonLabel(_parts.LanguageEnglishButton, T("英文", "English"));
        }

        private static void SetButtonLabel(Button button, string text)
        {
            TextMeshProUGUI? label = button.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
            if (label != null)
            {
                label.text = text;
            }
        }
    }

    private static bool UseZhUi()
    {
        try
        {
            ItemSpawnerPlugin.UiLanguageMode languageMode = ItemSpawnerPlugin.UiLanguage.Value;
            if (languageMode == ItemSpawnerPlugin.UiLanguageMode.ZhHans)
            {
                return true;
            }
            if (languageMode == ItemSpawnerPlugin.UiLanguageMode.English)
            {
                return false;
            }

            string lang = Locale.currentLangName;
            if (string.IsNullOrEmpty(lang))
            {
                lang = PlayerPrefs.GetString("locale");
            }
            if (string.IsNullOrEmpty(lang))
            {
                lang = "EN";
            }

            if (lang.Equals("EN", StringComparison.OrdinalIgnoreCase)
                || lang.StartsWith("EN-", StringComparison.OrdinalIgnoreCase)
                || lang.StartsWith("EN_", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return lang.IndexOf("中文", StringComparison.OrdinalIgnoreCase) >= 0
                || lang.IndexOf("ZH", StringComparison.OrdinalIgnoreCase) >= 0
                || lang.IndexOf("CN", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch
        {
            string cultureName = System.Globalization.CultureInfo.CurrentUICulture.Name;
            return cultureName.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string T(string zh, string en) => UseZhUi() ? zh : en;

    private static string CategoryLabel(string category)
    {
        return CategoryLabels.TryGetValue(category ?? string.Empty, out var label)
            ? T(label.Zh, label.En)
            : (category ?? string.Empty);
    }

    private SpawnerUI(GameObject root, Canvas canvas, RectTransform panelRect,
        TMP_InputField search, GameObject listView, GameObject settingsView, RectTransform content,
        TMP_InputField quantity, Slider durability, TextMeshProUGUI durabilityReadout,
        TextMeshProUGUI status)
    {
        _root = root;
        _canvas = canvas;
        _panelRect = panelRect;
        _searchInput = search;
        _listView = listView;
        _settingsView = settingsView;
        _scrollContent = content;
        _quantityInput = quantity;
        _durabilitySlider = durability;
        _durabilityReadout = durabilityReadout;
        _statusText = status;
    }

    public static SpawnerUI Create()
    {
        TMP_FontAsset font = FindFontAsset();
        _cachedFont = font;

        CleanupOrphanedRoots();
        EnsureEventSystem();

        GameObject? root = null;
        try
        {
            root = new GameObject("ItemSpawnerCanvas");
            UnityEngine.Object.DontDestroyOnLoad(root);
            Canvas canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1500;
            CanvasScaler scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            root.AddComponent<GraphicRaycaster>();

            // Backdrop fills the entire canvas, blocks clicks, and dims the scene.
            GameObject backdrop = UiBuilder.AddImage(root.transform, "Backdrop", BackdropColor, stretch: true);
            // Clicking the backdrop closes the panel.
            Button backdropBtn = backdrop.AddComponent<Button>();
            backdropBtn.transition = Selectable.Transition.None;

            // Main panel.
            int w = Mathf.Max(640, ItemSpawnerPlugin.PanelWidth.Value);
            int h = Mathf.Max(480, ItemSpawnerPlugin.PanelHeight.Value);
            GameObject panelGo = UiBuilder.AddImage(root.transform, "Panel", PanelColor, stretch: false);
            RectTransform panelRt = (RectTransform)panelGo.transform;
            panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            panelRt.sizeDelta = new Vector2(w, h);
            panelRt.anchoredPosition = Vector2.zero;
            panelRt.localScale = Vector3.one * ClampPanelScale(ItemSpawnerPlugin.PanelScale.Value);

            // Try to lift the actual crafting-panel background sprite from the
            // game so our window matches the in-game pixel-art border. Falls
            // back to a plain colored panel with an outline if unavailable.
            Sprite? gameBorderSprite = TryGetCraftingPanelSprite();
            ApplyGameBorder(panelGo, gameBorderSprite, PanelColor, addOutlineFallback: true);

            // Header strip with title + close button. Drag this strip to move
            // the whole panel.
            GameObject header = UiBuilder.AddImage(panelRt, "Header", HeaderColor, stretch: false);
            ApplyGameBorder(header, gameBorderSprite, HeaderColor);
            PanelDrag drag = header.AddComponent<PanelDrag>();
            drag.Target = panelRt;
            RectTransform headerRt = (RectTransform)header.transform;
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(1f, 1f);
            headerRt.pivot = new Vector2(0.5f, 1f);
            headerRt.sizeDelta = new Vector2(-12f, 44f);
            headerRt.anchoredPosition = new Vector2(0f, -6f);

            TextMeshProUGUI title = UiBuilder.AddTmp(headerRt, "Title", T("物品生成器", "Item Spawner"), font, 22f, BodyTextColor, TextAlignmentOptions.MidlineLeft);
            RectTransform titleRt = (RectTransform)title.transform;
            titleRt.anchorMin = new Vector2(0f, 0f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.offsetMin = new Vector2(16f, 0f);
            titleRt.offsetMax = new Vector2(-60f, 0f);

            GameObject closeBtnGo = UiBuilder.AddImage(headerRt, "CloseBtn", new Color(0.8f, 0.2f, 0.2f, 1f), stretch: false);
            RectTransform closeRt = (RectTransform)closeBtnGo.transform;
            closeRt.anchorMin = new Vector2(1f, 0.5f);
            closeRt.anchorMax = new Vector2(1f, 0.5f);
            closeRt.pivot = new Vector2(1f, 0.5f);
            closeRt.sizeDelta = new Vector2(36f, 32f);
            closeRt.anchoredPosition = new Vector2(-6f, 0f);
            TextMeshProUGUI closeLabel = UiBuilder.AddTmp(closeRt, "X", "x", font, 22f, Color.white, TextAlignmentOptions.Center);
            closeLabel.fontStyle = FontStyles.Bold;
            closeLabel.rectTransform.SetStretch();
            Button closeBtn = closeBtnGo.AddComponent<Button>();
            ColorBlock cb = closeBtn.colors;
            cb.highlightedColor = new Color(1f, 0.4f, 0.4f, 1f);
            closeBtn.colors = cb;

            // Toolbar row: search + category buttons. Anchored to top below header.
            GameObject toolbar = UiBuilder.AddImage(panelRt, "Toolbar", HeaderColor, stretch: false);
            ApplyGameBorder(toolbar, gameBorderSprite, HeaderColor);
            RectTransform toolbarRt = (RectTransform)toolbar.transform;
            toolbarRt.anchorMin = new Vector2(0f, 1f);
            toolbarRt.anchorMax = new Vector2(1f, 1f);
            toolbarRt.pivot = new Vector2(0.5f, 1f);
            toolbarRt.sizeDelta = new Vector2(-12f, 88f);
            toolbarRt.anchoredPosition = new Vector2(0f, -44f);

            // Search input.
            GameObject searchLabel = UiBuilder.AddTmp(toolbarRt, "SearchLabel", T("搜索：", "Search:"), font, 16f, BodyTextColor, TextAlignmentOptions.MidlineRight).gameObject;
            RectTransform searchLabelRt = (RectTransform)searchLabel.transform;
            searchLabelRt.anchorMin = new Vector2(0f, 1f);
            searchLabelRt.anchorMax = new Vector2(0f, 1f);
            searchLabelRt.pivot = new Vector2(0f, 1f);
            searchLabelRt.sizeDelta = new Vector2(60f, 36f);
            searchLabelRt.anchoredPosition = new Vector2(12f, -6f);

            TMP_InputField searchInput = UiBuilder.AddInputField(toolbarRt, "SearchInput", T("输入中文或英文物品 id...", "Enter item name or id..."), font, 16f);
            RectTransform searchInputRt = searchInput.GetComponent<RectTransform>();
            searchInputRt.anchorMin = new Vector2(0f, 1f);
            searchInputRt.anchorMax = new Vector2(1f, 1f);
            searchInputRt.pivot = new Vector2(0f, 1f);
            searchInputRt.sizeDelta = new Vector2(-90f, 36f);
            searchInputRt.anchoredPosition = new Vector2(78f, -6f);

            // Category filter buttons row.
            GameObject categoryRow = new("CategoryRow");
            categoryRow.transform.SetParent(toolbarRt, false);
            RectTransform categoryRt = categoryRow.AddComponent<RectTransform>();
            categoryRt.anchorMin = new Vector2(0f, 1f);
            categoryRt.anchorMax = new Vector2(1f, 1f);
            categoryRt.pivot = new Vector2(0f, 1f);
            categoryRt.sizeDelta = new Vector2(-124f, 36f);
            categoryRt.anchoredPosition = new Vector2(12f, -48f);
            HorizontalLayoutGroup hlg = categoryRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            GameObject settingsBtnGo = UiBuilder.AddImage(toolbarRt, "SettingsButton", new Color(0.18f, 0.18f, 0.22f, 1f), stretch: false);
            RectTransform settingsBtnRt = (RectTransform)settingsBtnGo.transform;
            settingsBtnRt.anchorMin = new Vector2(1f, 1f);
            settingsBtnRt.anchorMax = new Vector2(1f, 1f);
            settingsBtnRt.pivot = new Vector2(1f, 1f);
            settingsBtnRt.sizeDelta = new Vector2(86f, 36f);
            settingsBtnRt.anchoredPosition = new Vector2(-14f, -48f);
            Button settingsButton = settingsBtnGo.AddComponent<Button>();
            TextMeshProUGUI settingsButtonText = UiBuilder.AddTmp(settingsBtnGo.transform, "Label", T("设置", "Settings"), font, 14f, BodyTextColor, TextAlignmentOptions.Center);
            settingsButtonText.rectTransform.SetStretch();

            GameObject listView = new("ListView");
            listView.transform.SetParent(panelRt, false);
            RectTransform listViewRt = listView.AddComponent<RectTransform>();
            listViewRt.SetStretch();

            // Body area: scroll on the left, side controls on the right.
            const float sideWidth = 220f;
            const float topOffset = 44f + 88f; // header + toolbar
            const float bottomOffset = 14f;

            // ScrollView (left).
            GameObject scrollGo = new("ScrollView");
            scrollGo.transform.SetParent(listViewRt, false);
            RectTransform scrollRt = scrollGo.AddComponent<RectTransform>();
            scrollRt.anchorMin = new Vector2(0f, 0f);
            scrollRt.anchorMax = new Vector2(1f, 1f);
            scrollRt.pivot = new Vector2(0.5f, 0.5f);
            scrollRt.offsetMin = new Vector2(10f, bottomOffset);
            scrollRt.offsetMax = new Vector2(-(sideWidth + 18f), -topOffset);
            Image scrollBg = scrollGo.AddComponent<Image>();
            scrollBg.color = ScrollPanelColor;
            ApplyGameBorder(scrollGo, gameBorderSprite, ScrollPanelColor);
            ScrollRect scrollRect = scrollGo.AddComponent<ScrollRect>();
            scrollRect.horizontal = false;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = 32f;

            GameObject viewport = UiBuilder.AddImage(scrollRt, "Viewport", new Color(0f, 0f, 0f, 0f), stretch: true);
            viewport.AddComponent<RectMask2D>();
            RectTransform viewportRt = (RectTransform)viewport.transform;
            scrollRect.viewport = viewportRt;

            GameObject contentGo = new("Content");
            contentGo.transform.SetParent(viewport.transform, false);
            RectTransform contentRt = contentGo.AddComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(0f, 0f);
            VerticalLayoutGroup vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 2f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childAlignment = TextAnchor.UpperLeft;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            ContentSizeFitter csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scrollRect.content = contentRt;

            // Vertical scrollbar. AutoHideAndExpandViewport hides it when the
            // content fits and shrinks the viewport when it's visible so the
            // bar never overlaps the rows.
            Scrollbar verticalScrollbar = UiBuilder.AddVerticalScrollbar(scrollRt, "VerticalScrollbar");
            scrollRect.verticalScrollbar = verticalScrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            scrollRect.verticalScrollbarSpacing = 2f;

            // Side controls (right).
            GameObject side = UiBuilder.AddImage(listViewRt, "Side", SideColor, stretch: false);
            ApplyGameBorder(side, gameBorderSprite, SideColor);
            RectTransform sideRt = (RectTransform)side.transform;
            sideRt.anchorMin = new Vector2(1f, 0f);
            sideRt.anchorMax = new Vector2(1f, 1f);
            sideRt.pivot = new Vector2(1f, 0.5f);
            sideRt.sizeDelta = new Vector2(sideWidth, -(topOffset + bottomOffset));
            sideRt.anchoredPosition = new Vector2(-10f, -(topOffset - bottomOffset) * 0.5f);

            VerticalLayoutGroup sideVlg = side.AddComponent<VerticalLayoutGroup>();
            sideVlg.padding = new RectOffset(14, 14, 14, 14);
            sideVlg.spacing = 8f;
            sideVlg.childAlignment = TextAnchor.UpperCenter;
            sideVlg.childControlWidth = true;
            sideVlg.childControlHeight = true;
            sideVlg.childForceExpandWidth = true;
            sideVlg.childForceExpandHeight = false;

            UiBuilder.AddTmp(sideRt, "QuantityLabel", T("数量", "Quantity"), font, 14f, SubTextColor, TextAlignmentOptions.Left).MarkLayoutHeight(20f);
            TMP_InputField quantityInput = UiBuilder.AddInputField(sideRt, "QuantityInput", "1", font, 16f);
            quantityInput.GetOrAddLayoutElement().preferredHeight = 36f;
            quantityInput.contentType = TMP_InputField.ContentType.IntegerNumber;
            quantityInput.text = Mathf.Max(1, ItemSpawnerPlugin.DefaultQuantity.Value).ToString();

            UiBuilder.AddTmp(sideRt, "DurabilityLabel", T("耐久", "Condition"), font, 14f, SubTextColor, TextAlignmentOptions.Left).MarkLayoutHeight(20f);
            Slider durabilitySlider = UiBuilder.AddSlider(sideRt, "DurabilitySlider", 0f, 1f, Mathf.Clamp01(ItemSpawnerPlugin.DefaultDurability.Value));
            durabilitySlider.GetOrAddLayoutElement().preferredHeight = 28f;
            TextMeshProUGUI durabilityReadout = UiBuilder.AddTmp(sideRt, "DurabilityReadout", "100%", font, 14f, BodyTextColor, TextAlignmentOptions.Left);
            durabilityReadout.MarkLayoutHeight(20f);

            UiBuilder.AddTmp(sideRt, "ModeLabel", T("生成位置", "Spawn To"), font, 14f, SubTextColor, TextAlignmentOptions.Left).MarkLayoutHeight(20f);
            var (modeButtons, modeGroup) = UiBuilder.AddSegmentedButtons(sideRt, "ModeButtons", font,
                new[]
                {
                    (T("放入背包", "Inventory"), (int)ItemSpawnerPlugin.SpawnMode.AutoPickup),
                    (T("脚下落地", "At Feet"), (int)ItemSpawnerPlugin.SpawnMode.GroundAtPlayer),
                    (T("鼠标位置", "At Mouse"), (int)ItemSpawnerPlugin.SpawnMode.AtMouse),
                },
                vertical: true,
                buttonHeight: 32f);
            modeGroup.preferredHeight = 108f;

            // Status text is anchored absolutely to the bottom of the side panel
            // (not part of the vertical layout group) so it never overflows
            // regardless of how many side-panel controls we add later.
            TextMeshProUGUI statusText = UiBuilder.AddTmp(side.transform, "Status", "", font, 12f, AccentColor, TextAlignmentOptions.BottomLeft);
            RectTransform statusRt = statusText.rectTransform;
            statusRt.anchorMin = new Vector2(0f, 0f);
            statusRt.anchorMax = new Vector2(1f, 0f);
            statusRt.pivot = new Vector2(0.5f, 0f);
            statusRt.sizeDelta = new Vector2(-20f, 64f);
            statusRt.anchoredPosition = new Vector2(0f, 10f);
            statusText.enableWordWrapping = true;
            statusText.overflowMode = TextOverflowModes.Truncate;
            // Prevent the layout group from re-parenting / reflowing it.
            LayoutElement statusIgnore = statusText.GetOrAddLayoutElement();
            statusIgnore.ignoreLayout = true;

            // Footer hint.
            TextMeshProUGUI hint = UiBuilder.AddTmp(listViewRt, "Hint",
                T(
                    $"点击列表条目即按当前设置生成。{ItemSpawnerPlugin.GetToggleBindingLabel()} 切换面板，Esc 关闭。",
                    $"Click a list row to spawn with current settings. {ItemSpawnerPlugin.GetToggleBindingLabel()} toggles the panel, Esc closes it."),
                font, 12f, SubTextColor, TextAlignmentOptions.MidlineLeft);
            RectTransform hintRt = hint.rectTransform;
            hintRt.anchorMin = new Vector2(0f, 0f);
            hintRt.anchorMax = new Vector2(1f, 0f);
            hintRt.pivot = new Vector2(0.5f, 0f);
            hintRt.sizeDelta = new Vector2(-24f, 14f);
            hintRt.anchoredPosition = new Vector2(0f, 2f);

            SettingsViewParts settingsParts = CreateSettingsView(panelRt, font, gameBorderSprite, topOffset, bottomOffset);

            // Build UI manager and wire up everything.
            SpawnerUI ui = new(root, canvas, panelRt, searchInput, listView, settingsParts.Root, contentRt, quantityInput, durabilitySlider, durabilityReadout, statusText);

            closeBtn.onClick.AddListener(ui.Close);
            settingsButton.onClick.AddListener(() => ui.ShowSettingsPage(true));
            ui._backdropImage = backdrop.GetComponent<Image>();
            ui._settingsButton = settingsButton;
            ui._languageAutoButton = settingsParts.LanguageAutoButton;
            ui._languageZhButton = settingsParts.LanguageZhButton;
            ui._languageEnglishButton = settingsParts.LanguageEnglishButton;
            ui._mousePassthroughButton = settingsParts.MousePassthroughButton;
            ui._mousePassthroughValue = settingsParts.MousePassthroughValue;
            ui._scaleReadout = settingsParts.ScaleReadout;
            settingsParts.LanguageAutoButton.onClick.AddListener(() => ui.SetLanguageMode(ItemSpawnerPlugin.UiLanguageMode.Auto));
            settingsParts.LanguageZhButton.onClick.AddListener(() => ui.SetLanguageMode(ItemSpawnerPlugin.UiLanguageMode.ZhHans));
            settingsParts.LanguageEnglishButton.onClick.AddListener(() => ui.SetLanguageMode(ItemSpawnerPlugin.UiLanguageMode.English));
            settingsParts.MousePassthroughButton.onClick.AddListener(ui.ToggleMousePassthrough);
            settingsParts.ScaleSlider.onValueChanged.AddListener(ui.SetPanelScale);

            // Mode buttons hook.
            for (int i = 0; i < modeButtons.Length; i++)
            {
                int modeValue = modeButtons[i].value;
                modeButtons[i].button.onClick.AddListener(() => ui.SetSpawnMode((ItemSpawnerPlugin.SpawnMode)modeValue));
            }
            ui.SetSpawnMode(ItemSpawnerPlugin.DefaultMode.Value);
            ui._modeButtons = modeButtons;

            ui._categoryRow = categoryRt;
            ui.BuildCategoryButtons(font);
            ui.LoadFavorites();
            ui.ShowSettingsPage(false);

            searchInput.onValueChanged.AddListener(s =>
            {
                ui._searchTerm = (s ?? string.Empty).Trim();
                ui.RebuildList();
            });

            durabilitySlider.onValueChanged.AddListener(v =>
            {
                durabilityReadout.text = $"{Mathf.RoundToInt(v * 100f)}%";
            });
            durabilityReadout.text = $"{Mathf.RoundToInt(durabilitySlider.value * 100f)}%";

            ui.PopulateItems();
            ui.RebuildList();

            // Start hidden; the caller toggles.
            root.SetActive(false);
            return ui;
        }
        catch
        {
            if (root != null)
            {
                UnityEngine.Object.Destroy(root);
            }
            throw;
        }
    }

    private (Button button, int value)[] _modeButtons = Array.Empty<(Button, int)>();
    private RectTransform _categoryRow = null!;
    private ItemSpawnerPlugin.SpawnMode _spawnMode;

    public void Toggle()
    {
        if (_root.activeSelf) Close();
        else Open();
    }

    public void Open()
    {
        _root.SetActive(true);
        IsOpen = true;
        UpdateBackdropRaycast();
        EventSystem.current?.SetSelectedGameObject(_searchInput.gameObject);
        if (!_settingsOpen)
        {
            _searchInput.ActivateInputField();
        }
    }

    public void Close()
    {
        _searchInput.DeactivateInputField();
        EventSystem.current?.SetSelectedGameObject(null);
        _root.SetActive(false);
        IsOpen = false;
    }

    public void Destroy()
    {
        if (_root != null) UnityEngine.Object.Destroy(_root);
        IsOpen = false;
    }

    internal void ShowSettingsPage(bool show)
    {
        _settingsOpen = show;
        _listView.SetActive(!show);
        _settingsView.SetActive(show);
        _searchInput.interactable = !show;
        if (show)
        {
            _searchInput.DeactivateInputField();
            EventSystem.current?.SetSelectedGameObject(null);
        }
        else if (IsOpen)
        {
            EventSystem.current?.SetSelectedGameObject(_searchInput.gameObject);
            _searchInput.ActivateInputField();
        }

        RefreshSettingsVisuals();
        HighlightCategory(_activeCategory);
    }

    internal static bool BlockGameMouseInput()
    {
        if (!IsOpen)
        {
            return false;
        }

        return !ItemSpawnerPlugin.IsMousePassthroughEnabled();
    }

    internal static bool IsPointerOverPanel()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
        {
            return false;
        }

        PointerEventData pointerData = new(eventSystem)
        {
            position = Input.mousePosition
        };
        List<RaycastResult> results = new();
        eventSystem.RaycastAll(pointerData, results);
        foreach (RaycastResult result in results)
        {
            if (result.gameObject == null)
            {
                continue;
            }

            Transform t = result.gameObject.transform;
            while (t != null)
            {
                if (t.gameObject.name == "Panel")
                {
                    return true;
                }
                t = t.parent;
            }
        }

        return false;
    }

    private void SetLanguageMode(ItemSpawnerPlugin.UiLanguageMode mode)
    {
        if (ItemSpawnerPlugin.UiLanguage.Value != mode)
        {
            ItemSpawnerPlugin.UiLanguage.Value = mode;
            ItemSpawnerPlugin.SaveConfigSafe();
        }

        RefreshLocalizedText();
        RefreshSettingsVisuals();
    }

    private void ToggleMousePassthrough()
    {
        ItemSpawnerPlugin.MousePassthrough.Value = !ItemSpawnerPlugin.MousePassthrough.Value;
        EventSystem.current?.SetSelectedGameObject(null);
        UpdateBackdropRaycast();
        RefreshSettingsVisuals();
        Canvas.ForceUpdateCanvases();
        ItemSpawnerPlugin.SaveConfigSafe();
    }

    private void SetPanelScale(float value)
    {
        float scale = ClampPanelScale(value);
        _panelRect.localScale = Vector3.one * scale;
        UpdateScaleReadout(scale);
        if (Mathf.Abs(ItemSpawnerPlugin.PanelScale.Value - scale) > 0.001f)
        {
            ItemSpawnerPlugin.PanelScale.Value = scale;
            ItemSpawnerPlugin.SaveConfigSafe();
        }
    }

    private void RefreshSettingsVisuals()
    {
        HighlightButton(_settingsButton, _settingsOpen);
        HighlightButton(_languageAutoButton, ItemSpawnerPlugin.UiLanguage.Value == ItemSpawnerPlugin.UiLanguageMode.Auto);
        HighlightButton(_languageZhButton, ItemSpawnerPlugin.UiLanguage.Value == ItemSpawnerPlugin.UiLanguageMode.ZhHans);
        HighlightButton(_languageEnglishButton, ItemSpawnerPlugin.UiLanguage.Value == ItemSpawnerPlugin.UiLanguageMode.English);
        HighlightButton(_mousePassthroughButton, ItemSpawnerPlugin.MousePassthrough.Value);

        if (_mousePassthroughValue != null)
        {
            _mousePassthroughValue.text = ItemSpawnerPlugin.MousePassthrough.Value
                ? T("开启", "On")
                : T("关闭", "Off");
            _mousePassthroughValue.color = ItemSpawnerPlugin.MousePassthrough.Value ? AccentColor : SubTextColor;
            _mousePassthroughValue.SetAllDirty();
            _mousePassthroughValue.ForceMeshUpdate();
        }

        UpdateScaleReadout(ClampPanelScale(ItemSpawnerPlugin.PanelScale.Value));
        UpdateBackdropRaycast();
    }

    private void RefreshLocalizedText()
    {
        TextMeshProUGUI? settingsText = _settingsButton?.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
        if (settingsText != null) settingsText.text = T("设置", "Settings");

        if (_settingsView.TryGetComponent<SettingsViewBinding>(out var settingsBinding))
        {
            settingsBinding.RefreshText();
        }

        for (int i = 0; i < _categoryButtons.Count; i++)
        {
            Button btn = _categoryButtons[i];
            string key = btn.name.Substring("Cat_".Length);
            TextMeshProUGUI? label = btn.transform.Find("Label")?.GetComponent<TextMeshProUGUI>();
            if (label == null) continue;
            if (key == "all") label.text = T("全部", "All");
            else if (key == FavoritesCategoryKey) label.text = T("收藏", "Favorites");
            else label.text = CategoryLabel(key);
        }

        foreach (ItemEntry entry in _allItems)
        {
            entry.CategoryLabel = CategoryLabel(entry.Category);
        }
        RebuildList();
    }

    private static SettingsViewParts CreateSettingsView(RectTransform panelRt, TMP_FontAsset font, Sprite? gameBorderSprite, float topOffset, float bottomOffset)
    {
        SettingsViewParts parts = new();

        GameObject root = UiBuilder.AddImage(panelRt, "SettingsView", ScrollPanelColor, stretch: false);
        ApplyGameBorder(root, gameBorderSprite, ScrollPanelColor);
        RectTransform rt = (RectTransform)root.transform;
        rt.anchorMin = new Vector2(0f, 0f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.offsetMin = new Vector2(10f, bottomOffset);
        rt.offsetMax = new Vector2(-10f, -topOffset);
        root.SetActive(false);
        parts.Root = root;

        VerticalLayoutGroup layout = root.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(24, 24, 20, 20);
        layout.spacing = 12f;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        TextMeshProUGUI title = UiBuilder.AddTmp(root.transform, "SettingsTitle", T("设置", "Settings"), font, 22f, BodyTextColor, TextAlignmentOptions.Left);
        title.fontStyle = FontStyles.Bold;
        title.MarkLayoutHeight(30f);
        parts.Title = title;

        TextMeshProUGUI langLabel = UiBuilder.AddTmp(root.transform, "LanguageLabel", T("语言设置", "Language"), font, 15f, SubTextColor, TextAlignmentOptions.Left);
        langLabel.MarkLayoutHeight(22f);
        parts.LanguageLabel = langLabel;
        var languageButtons = UiBuilder.AddSegmentedButtons(root.transform, "LanguageButtons", font,
            new[]
            {
                (T("跟随游戏", "Auto"), 0),
                (T("中文", "ZH"), 1),
                (T("英文", "English"), 2),
            },
            vertical: false,
            buttonHeight: 34f);
        languageButtons.group.preferredHeight = 34f;
        parts.LanguageAutoButton = languageButtons.buttons[0].button;
        parts.LanguageZhButton = languageButtons.buttons[1].button;
        parts.LanguageEnglishButton = languageButtons.buttons[2].button;

        parts.MousePassthroughButton = CreateSettingsRowButton(root.transform, font,
            T("穿透", "Passthrough"),
            T("关闭", "Off"),
            out TextMeshProUGUI mouseLabel,
            out TextMeshProUGUI mouseValue);
        parts.MousePassthroughLabel = mouseLabel;
        parts.MousePassthroughValue = mouseValue;

        TextMeshProUGUI scaleLabel = UiBuilder.AddTmp(root.transform, "ScaleLabel", T("页面尺寸缩放比例", "Panel Scale"), font, 15f, SubTextColor, TextAlignmentOptions.Left);
        scaleLabel.MarkLayoutHeight(22f);
        parts.ScaleLabel = scaleLabel;
        GameObject scaleRow = new("ScaleRow");
        scaleRow.transform.SetParent(root.transform, false);
        scaleRow.AddComponent<RectTransform>();
        scaleRow.AddComponent<LayoutElement>().preferredHeight = 36f;
        HorizontalLayoutGroup scaleLayout = scaleRow.AddComponent<HorizontalLayoutGroup>();
        scaleLayout.spacing = 10f;
        scaleLayout.childControlWidth = true;
        scaleLayout.childControlHeight = true;
        scaleLayout.childForceExpandWidth = true;
        scaleLayout.childForceExpandHeight = true;
        Slider scaleSlider = UiBuilder.AddSlider(scaleRow.transform, "ScaleSlider", 0.75f, 1.35f, ClampPanelScale(ItemSpawnerPlugin.PanelScale.Value));
        scaleSlider.GetOrAddLayoutElement().preferredHeight = 30f;
        TextMeshProUGUI scaleReadout = UiBuilder.AddTmp(scaleRow.transform, "ScaleReadout", "", font, 14f, BodyTextColor, TextAlignmentOptions.MidlineRight);
        LayoutElement readoutLayout = scaleReadout.GetOrAddLayoutElement();
        readoutLayout.preferredWidth = 70f;
        readoutLayout.flexibleWidth = 0f;
        parts.ScaleSlider = scaleSlider;
        parts.ScaleReadout = scaleReadout;

        TextMeshProUGUI aboutTitle = UiBuilder.AddTmp(root.transform, "AboutTitle", T("关于", "About"), font, 15f, SubTextColor, TextAlignmentOptions.Left);
        aboutTitle.MarkLayoutHeight(24f);
        parts.AboutTitle = aboutTitle;
        TextMeshProUGUI aboutText = UiBuilder.AddTmp(root.transform, "AboutText",
            T(
                $"物品生成器 v{ItemSpawnerPlugin.PluginVersion}\nGUID: {ItemSpawnerPlugin.PluginGuid}\n作者: {ItemSpawnerPlugin.PluginAuthor}\n热键: {ItemSpawnerPlugin.GetToggleBindingLabel()}",
                $"{ItemSpawnerPlugin.PluginName} v{ItemSpawnerPlugin.PluginVersion}\nGUID: {ItemSpawnerPlugin.PluginGuid}\nAuthor: {ItemSpawnerPlugin.PluginAuthor}\nHotkey: {ItemSpawnerPlugin.GetToggleBindingLabel()}"),
            font, 13f, BodyTextColor, TextAlignmentOptions.TopLeft);
        aboutText.enableWordWrapping = true;
        aboutText.overflowMode = TextOverflowModes.Truncate;
        aboutText.MarkLayoutHeight(88f);
        parts.AboutText = aboutText;

        SettingsViewBinding binding = root.AddComponent<SettingsViewBinding>();
        binding.Bind(parts);
        return parts;
    }

    private static Button CreateSettingsRowButton(Transform parent, TMP_FontAsset font, string label, string value, out TextMeshProUGUI labelText, out TextMeshProUGUI valueText)
    {
        GameObject row = UiBuilder.AddImage(parent, label.Replace(" ", "") + "Row", new Color(0.11f, 0.11f, 0.14f, 0.88f), stretch: false);
        row.AddComponent<LayoutElement>().preferredHeight = 42f;
        Button button = row.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        ColorBlock cb = button.colors;
        cb.highlightedColor = new Color(0.25f, 0.40f, 0.55f, 0.95f);
        cb.pressedColor = AccentColor;
        cb.fadeDuration = 0.05f;
        button.colors = cb;

        labelText = UiBuilder.AddTmp(row.transform, "Label", label, font, 15f, BodyTextColor, TextAlignmentOptions.MidlineLeft);
        RectTransform labelRt = labelText.rectTransform;
        labelRt.anchorMin = new Vector2(0f, 0f);
        labelRt.anchorMax = new Vector2(1f, 1f);
        labelRt.offsetMin = new Vector2(12f, 0f);
        labelRt.offsetMax = new Vector2(-140f, 0f);

        valueText = UiBuilder.AddTmp(row.transform, "Value", value, font, 14f, SubTextColor, TextAlignmentOptions.MidlineRight);
        RectTransform valueRt = valueText.rectTransform;
        valueRt.anchorMin = new Vector2(1f, 0f);
        valueRt.anchorMax = new Vector2(1f, 1f);
        valueRt.pivot = new Vector2(1f, 0.5f);
        valueRt.sizeDelta = new Vector2(120f, 0f);
        valueRt.anchoredPosition = new Vector2(-12f, 0f);
        return button;
    }

    private void UpdateScaleReadout(float scale)
    {
        if (_scaleReadout != null)
        {
            _scaleReadout.text = $"{Mathf.RoundToInt(scale * 100f)}%";
        }
    }

    private static float ClampPanelScale(float value) => Mathf.Clamp(value <= 0f ? 1f : value, 0.75f, 1.35f);

    private void UpdateBackdropRaycast()
    {
        if (_backdropImage != null)
        {
            _backdropImage.raycastTarget = !ItemSpawnerPlugin.MousePassthrough.Value;
        }
    }

    private static void HighlightButton(Button? button, bool selected)
    {
        if (button == null)
        {
            return;
        }

        Color color = selected ? AccentColor : new Color(0.18f, 0.18f, 0.22f, 1f);
        Image image = button.GetComponent<Image>();
        if (image != null)
        {
            image.color = color;
            image.SetAllDirty();
        }
        ColorBlock cb = button.colors;
        cb.normalColor = color;
        cb.selectedColor = color;
        cb.highlightedColor = selected ? AccentColor : new Color(0.35f, 0.50f, 0.65f, 1f);
        cb.pressedColor = AccentColor;
        button.colors = cb;
    }

    private void SetSpawnMode(ItemSpawnerPlugin.SpawnMode mode)
    {
        _spawnMode = mode;
        foreach (var (btn, value) in _modeButtons)
        {
            ColorBlock cb = btn.colors;
            cb.normalColor = value == (int)mode
                ? AccentColor
                : new Color(0.18f, 0.18f, 0.22f, 1f);
            cb.selectedColor = cb.normalColor;
            btn.colors = cb;
        }
    }

    private void BuildCategoryButtons(TMP_FontAsset font)
    {
        // Always-on "all".
        AddCategoryButton(font, "all", T("全部", "All"));
        AddCategoryButton(font, FavoritesCategoryKey, T("收藏", "Favorites"));
        foreach (var kv in CategoryLabels)
        {
            AddCategoryButton(font, kv.Key, T(kv.Value.Zh, kv.Value.En));
        }
        HighlightCategory(_activeCategory);
    }

    private void AddCategoryButton(TMP_FontAsset font, string key, string label)
    {
        GameObject go = UiBuilder.AddImage(_categoryRow, "Cat_" + key, new Color(0.18f, 0.18f, 0.22f, 1f), stretch: false);
        LayoutElement le = go.AddComponent<LayoutElement>();
        le.preferredHeight = 30f;
        le.preferredWidth = 70f;
        le.minWidth = 50f;
        Button btn = go.AddComponent<Button>();
        TextMeshProUGUI t = UiBuilder.AddTmp(go.transform, "Label", label, font, 14f, BodyTextColor, TextAlignmentOptions.Center);
        ((RectTransform)t.transform).SetStretch();
        string k = key;
        btn.onClick.AddListener(() =>
        {
            _activeCategory = k;
            ShowSettingsPage(false);
            HighlightCategory(k);
            RebuildList();
        });
        _categoryButtons.Add(btn);
    }

    private void HighlightCategory(string key)
    {
        for (int i = 0; i < _categoryButtons.Count; i++)
        {
            Button btn = _categoryButtons[i];
            string thisKey = btn.name.Substring("Cat_".Length);
            HighlightButton(btn, !_settingsOpen && thisKey == key);
        }
    }

    private void PopulateItems()
    {
        _allItems.Clear();
        if (Item.GlobalItems == null || Item.GlobalItems.Count == 0)
        {
            _statusText.text = T("尚未加载物品注册表（请进入游戏后再打开面板）。", "Item registry not loaded yet. Open this panel after entering the game.");
            return;
        }
        foreach (KeyValuePair<string, ItemInfo> kv in Item.GlobalItems)
        {
            string id = kv.Key;
            ItemInfo info = kv.Value;
            if (info == null) continue;
            string localized = SafeLocaleGet(id);
            // If no translation is available (locale fallback returns the key
            // itself), surface that gracefully.
            string displayName = string.IsNullOrEmpty(localized) || localized == id
                ? (string.IsNullOrEmpty(info.fullName) ? id : info.fullName)
                : localized;
            string category = info.category ?? "custom";
            _allItems.Add(new ItemEntry
            {
                Id = id,
                DisplayName = displayName,
                Category = category,
                CategoryLabel = CategoryLabel(category),
                IsFavorite = _favoriteIds.Contains(id),
                TooltipName = BuildTooltipName(id, info),
                TooltipDescription = BuildTooltipDescription(info),
                SearchKey = (displayName + "" + id).ToLowerInvariant(),
            });
        }
        _allItems.Sort((a, b) =>
        {
            int c = string.Compare(a.Category, b.Category, StringComparison.Ordinal);
            return c != 0 ? c : string.Compare(a.DisplayName, b.DisplayName, StringComparison.Ordinal);
        });
        _statusText.text = T($"已加载 {_allItems.Count} 个物品。", $"Loaded {_allItems.Count} items.");
    }

    private static string SafeLocaleGet(string id)
    {
        try { return Locale.GetItem(id); } catch { return id; }
    }

    private static string BuildTooltipName(string id, ItemInfo info)
    {
        if (info.rec != null && !IsRecognizable(info.rec))
        {
            return UnknownNameForCategory(info.category);
        }

        return string.IsNullOrEmpty(info.fullName) ? SafeLocaleGet(id) : info.fullName;
    }

    private static string BuildTooltipDescription(ItemInfo info)
    {
        if (info.rec != null && !IsRecognizable(info.rec))
        {
            string warning = Locale.GetOther("unknownobjectwarning").Replace("<>", info.rec.min.ToString());
            return Locale.GetOther("unknownobjectdsc") + "\n\n<color=#fc037b>" + warning;
        }

        string description = info.description ?? string.Empty;
        string weight = Locale.GetOther("weight") + ": " + info.weight.ToString("0.##") + "u";
        return description + "\n\n<color=#ffffff><sprite index=0 tint=1>" + weight;
    }

    private static bool IsRecognizable(Recognition rec)
    {
        try
        {
            return rec.recognizable;
        }
        catch
        {
            return true;
        }
    }

    private static string UnknownNameForCategory(string? category)
    {
        switch (category)
        {
            case "medical":
            case "drug":
            case "tool":
            case "container":
            case "utility":
            case "water":
            case "food":
                return Locale.GetOther("unknown" + category);
            default:
                return Locale.GetOther("unknownobject");
        }
    }

    public static Color GetCategoryColor(string category)
    {
        return CategoryBadgeColors.TryGetValue(category ?? "", out Color c) ? c : BadgeColor;
    }

    public static Color GetFavoriteColor(bool isFavorite)
    {
        // Gold/yellow for active favorite — high contrast against the dark
        // panel and matches the conventional star metaphor.
        return isFavorite ? new Color(1f, 0.84f, 0.25f, 1f) : SubTextColor;
    }

    private void LoadFavorites()
    {
        _favoriteIds.Clear();
        foreach (string rawId in (ItemSpawnerPlugin.FavoriteItemIds.Value ?? string.Empty)
                     .Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            string id = rawId.Trim();
            if (!string.IsNullOrEmpty(id))
            {
                _favoriteIds.Add(id);
            }
        }
    }

    internal void ToggleFavorite(string itemId)
    {
        if (string.IsNullOrEmpty(itemId))
        {
            return;
        }

        bool isFavorite = !_favoriteIds.Remove(itemId);
        if (isFavorite)
        {
            _favoriteIds.Add(itemId);
        }

        foreach (ItemEntry entry in _allItems)
        {
            if (entry.Id == itemId)
            {
                entry.IsFavorite = isFavorite;
                break;
            }
        }

        // Defensive immediate-paint of the clicked row's star so the user
        // sees feedback even if RebuildList is briefly delayed (e.g. by a
        // long layout pass on a list with many items).
        foreach (GameObject rowObj in _rowObjects)
        {
            if (rowObj == null || !rowObj.activeSelf) continue;
            RowBinding b = rowObj.GetComponent<RowBinding>();
            if (b != null) b.RefreshFavoriteIfId(itemId);
        }

        // Rebuild list BEFORE persisting. Config.Save() does a synchronous
        // disk write that can take 10-50ms; we don't want star feedback to
        // wait for it.
        RebuildList();
        PersistFavorites();
    }

    private void PersistFavorites()
    {
        HashSet<string> validIds = _allItems
            .Select(entry => entry.Id)
            .ToHashSet(StringComparer.Ordinal);
        string[] sanitized = _favoriteIds
            .Where(validIds.Contains)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToArray();

        _favoriteIds.Clear();
        _favoriteIds.UnionWith(sanitized);

        string serialized = string.Join("|", sanitized);
        if (ItemSpawnerPlugin.FavoriteItemIds.Value == serialized)
        {
            return;
        }

        ItemSpawnerPlugin.FavoriteItemIds.Value = serialized;
        ItemSpawnerPlugin.SaveConfigSafe();
    }

    private static readonly Dictionary<string, Sprite?> _spriteCache = new();

    // Look up the SpriteRenderer sprite on the item's resource prefab. We
    // memoise the result (including a null sentinel) so each prefab is loaded
    // only once.
    internal static Sprite? GetItemSprite(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (_spriteCache.TryGetValue(id, out Sprite? cached))
        {
            return cached;
        }

        Sprite? result = null;
        try
        {
            GameObject? prefab = Resources.Load<GameObject>(id);
            if (prefab != null)
            {
                SpriteRenderer? sr = prefab.GetComponent<SpriteRenderer>();
                if (sr != null) result = sr.sprite;
            }
        }
        catch { /* ignore */ }
        _spriteCache[id] = result;
        return result;
    }

    private static Sprite? _cachedPanelSprite;
    private static bool _triedPanelSpriteLookup;

    private static Sprite? TryGetCraftingPanelSprite()
    {
        if (_triedPanelSpriteLookup) return _cachedPanelSprite;
        _triedPanelSpriteLookup = true;
        try
        {
            PlayerCamera? pc = PlayerCamera.main;
            if (pc == null) return null;
            GameObject? panel = pc.craftingPanel;
            if (panel == null) return null;
            // Probe the panel + its first couple of layers for an Image with a
            // sprite. The crafting panel root sometimes is just a container,
            // with the actual border on a child.
            foreach (Image img in panel.GetComponentsInChildren<Image>(true))
            {
                if (img == null || img.sprite == null) continue;
                if (img.type != Image.Type.Sliced && img.type != Image.Type.Tiled) continue;
                // Prefer a sliced sprite (panel border) over a square one.
                _cachedPanelSprite = img.sprite;
                return _cachedPanelSprite;
            }
            // Fallback: first sprite of any type
            Image fallback = panel.GetComponent<Image>();
            if (fallback != null) _cachedPanelSprite = fallback.sprite;
        }
        catch { /* ignore */ }
        return _cachedPanelSprite;
    }

    private static void ApplyGameBorder(GameObject target, Sprite? borderSprite, Color fallbackColor, bool addOutlineFallback = false)
    {
        Image image = target.GetComponent<Image>() ?? target.AddComponent<Image>();
        if (borderSprite != null)
        {
            image.sprite = borderSprite;
            image.type = Image.Type.Sliced;
            image.color = new Color(1f, 1f, 1f, fallbackColor.a);

            Outline? existingOutline = target.GetComponent<Outline>();
            if (existingOutline != null)
            {
                existingOutline.enabled = false;
            }
            return;
        }

        image.sprite = null;
        image.type = Image.Type.Simple;
        image.color = fallbackColor;

        if (!addOutlineFallback)
        {
            return;
        }

        Outline outline = target.GetComponent<Outline>() ?? target.AddComponent<Outline>();
        outline.effectColor = AccentColor;
        outline.effectDistance = new Vector2(2f, -2f);
        outline.enabled = true;
    }

    private static void EnsureEventSystem()
    {
        if (EventSystem.current != null)
        {
            return;
        }

        foreach (EventSystem existing in Resources.FindObjectsOfTypeAll<EventSystem>())
        {
            if (existing == null)
            {
                continue;
            }

            ItemSpawnerPlugin.LoggerShim.Info("[diag] Reusing existing EventSystem instance.");
            if (existing.gameObject.scene.name != "DontDestroyOnLoad")
            {
                UnityEngine.Object.DontDestroyOnLoad(existing.gameObject);
            }
            return;
        }

        GameObject go = new("ItemSpawner.EventSystem");
        UnityEngine.Object.DontDestroyOnLoad(go);
        go.AddComponent<EventSystem>();
        go.AddComponent<StandaloneInputModule>();
        ItemSpawnerPlugin.LoggerShim.Info("[diag] Created runtime EventSystem.");
    }

    private static void CleanupOrphanedRoots()
    {
        foreach (Canvas canvas in Resources.FindObjectsOfTypeAll<Canvas>())
        {
            if (canvas == null || canvas.gameObject == null)
            {
                continue;
            }

            if (canvas.gameObject.name != "ItemSpawnerCanvas")
            {
                continue;
            }

            UnityEngine.Object.Destroy(canvas.gameObject);
            ItemSpawnerPlugin.LoggerShim.Warn("[diag] Destroyed orphaned item-spawner canvas before rebuild.");
        }
    }

    private void RebuildList()
    {
        // Reuse old rows when possible to keep allocations bounded.
        IEnumerable<ItemEntry> filtered = _allItems;
        if (_activeCategory == FavoritesCategoryKey)
        {
            filtered = filtered.Where(e => e.IsFavorite);
        }
        else if (_activeCategory != "all")
        {
            filtered = filtered.Where(e => e.Category == _activeCategory);
        }
        if (!string.IsNullOrEmpty(_searchTerm))
        {
            string needle = _searchTerm.ToLowerInvariant();
            filtered = filtered.Where(e => e.SearchKey.Contains(needle));
        }

        List<ItemEntry> result = filtered.Take(500).ToList();

        // Grow / shrink row pool.
        while (_rowObjects.Count < result.Count)
        {
            GameObject row = CreateRow(_rowObjects.Count);
            _rowObjects.Add(row);
        }
        for (int i = 0; i < _rowObjects.Count; i++)
        {
            GameObject row = _rowObjects[i];
            if (i >= result.Count)
            {
                row.SetActive(false);
                continue;
            }
            row.SetActive(true);
            ItemEntry e = result[i];
            RowBinding b = row.GetComponent<RowBinding>();
            b.Bind(e, i);
        }

        // Force layout rebuild so scroll content height is correct.
        LayoutRebuilder.ForceRebuildLayoutImmediate(_scrollContent);
    }

    private GameObject CreateRow(int index)
    {
        // Try to clone the game's own RecipeBox prefab. It already has the
        // retro pixel border, a green "+" sprite, an INT/badge text, and an
        // Image slot for the item sprite — exactly the layout the player
        // recognises from the crafting menu.
        GameObject? row = null;
        try
        {
            row = Utils.Create("Special/RecipeBox", _scrollContent);
        }
        catch { row = null; }

        if (row != null)
        {
            return ConfigureClonedRow(row);
        }

        // Fallback — build a custom row if the prefab isn't available
        // (shouldn't normally happen).
        return CreateCustomRow(index);
    }

    private GameObject ConfigureClonedRow(GameObject row)
    {
        // Strip any UI component that might fight ours.
        UITooltip? tooltip = row.GetComponent<UITooltip>();
        if (tooltip != null) UnityEngine.Object.Destroy(tooltip);

        RectTransform rowRt = (RectTransform)row.transform;
        // Game positions these manually at -i*64; we use a VerticalLayoutGroup,
        // so reset anchored position and let the layout group place it.
        rowRt.anchoredPosition = Vector2.zero;

        // Fix the row's height so VerticalLayoutGroup gives it the right slot.
        LayoutElement le = row.transform.GetOrAddLayoutElement();
        le.preferredHeight = 60f;
        le.minHeight = 60f;
        le.flexibleHeight = 0f;

        // Reset the Button's click handler. The prefab's Button has a default
        // craft-recipe handler attached; replace with ours.
        Button btn = row.GetComponent<Button>() ?? row.AddComponent<Button>();
        btn.onClick.RemoveAllListeners();
        ColorBlock cb = btn.colors;
        cb.normalColor = Color.white;
        cb.highlightedColor = new Color(0.75f, 0.95f, 0.75f, 1f);
        cb.pressedColor = new Color(0.55f, 0.95f, 0.55f, 1f);
        cb.fadeDuration = 0.05f;
        btn.colors = cb;

        // Try to pick up the three labelled children (name / int / sprite) the
        // game uses.  Be defensive — if the prefab structure ever changes we
        // want to fail gracefully rather than NullRef.
        TextMeshProUGUI? nameText = null;
        TextMeshProUGUI? auxText = null;
        Image? itemImg = null;
        if (row.transform.childCount > 0)
            nameText = row.transform.GetChild(0).GetComponent<TextMeshProUGUI>();
        if (row.transform.childCount > 1)
            auxText = row.transform.GetChild(1).GetComponent<TextMeshProUGUI>();
        if (row.transform.childCount > 2)
            itemImg = row.transform.GetChild(2).GetComponent<Image>();

        var (favoriteBtn, favoriteLabel) = CreateFavoriteButton(row.transform, "FavoriteButton");
        UITooltip? itemTooltip = PrepareIconTooltip(itemImg);
        RowBinding binding = row.AddComponent<RowBinding>();
        binding.InitCloned(this, btn, nameText, auxText, itemImg, itemTooltip, favoriteBtn, favoriteLabel);
        return row;
    }

    private GameObject CreateCustomRow(int index)
    {
        GameObject row = UiBuilder.AddImage(_scrollContent, "Row" + index, index % 2 == 0 ? RowEvenColor : RowOddColor, stretch: false);
        // Belt-and-suspenders: also pin the RectTransform height in case the
        // layout group's childControlHeight gets turned off later.
        RectTransform rowRt = (RectTransform)row.transform;
        rowRt.sizeDelta = new Vector2(rowRt.sizeDelta.x, 32f);
        LayoutElement le = row.AddComponent<LayoutElement>();
        le.preferredHeight = 32f;
        le.minHeight = 32f;
        le.flexibleHeight = 0f;

        Button btn = row.AddComponent<Button>();
        ColorBlock cb = btn.colors;
        cb.normalColor = index % 2 == 0 ? RowEvenColor : RowOddColor;
        cb.highlightedColor = RowHoverColor;
        cb.pressedColor = AccentColor;
        cb.selectedColor = cb.normalColor;
        cb.fadeDuration = 0.05f;
        btn.colors = cb;

        // Category badge (left).
        GameObject badge = UiBuilder.AddImage(row.transform, "Badge", BadgeColor, stretch: false);
        RectTransform badgeRt = (RectTransform)badge.transform;
        badgeRt.anchorMin = new Vector2(0f, 0.5f);
        badgeRt.anchorMax = new Vector2(0f, 0.5f);
        badgeRt.pivot = new Vector2(0f, 0.5f);
        badgeRt.sizeDelta = new Vector2(56f, 20f);
        badgeRt.anchoredPosition = new Vector2(8f, 0f);
        Image badgeImg = badge.GetComponent<Image>();
        badgeImg.raycastTarget = false;
        TextMeshProUGUI badgeText = UiBuilder.AddTmp(badgeRt, "Text", "", _cachedFont, 11f, BadgeTextColor, TextAlignmentOptions.Center);
        badgeText.rectTransform.SetStretch();
        badgeText.fontStyle = FontStyles.Bold;

        TextMeshProUGUI cnName = UiBuilder.AddTmp(row.transform, "Name", "", _cachedFont, 15f, BodyTextColor, TextAlignmentOptions.MidlineLeft);
        RectTransform cnRt = cnName.rectTransform;
        cnRt.anchorMin = new Vector2(0f, 0f);
        cnRt.anchorMax = new Vector2(1f, 1f);
        cnRt.offsetMin = new Vector2(72f, 0f);
        cnRt.offsetMax = new Vector2(-150f, 0f);

        TextMeshProUGUI idText = UiBuilder.AddTmp(row.transform, "Id", "", _cachedFont, 11f, SubTextColor, TextAlignmentOptions.MidlineRight);
        RectTransform idRt = idText.rectTransform;
        idRt.anchorMin = new Vector2(1f, 0f);
        idRt.anchorMax = new Vector2(1f, 1f);
        idRt.pivot = new Vector2(1f, 0.5f);
        idRt.sizeDelta = new Vector2(104f, 0f);
        idRt.anchoredPosition = new Vector2(-44f, 0f);
        cnRt.offsetMax = new Vector2(-160f, 0f);

        var (favoriteBtn, favoriteLabel) = CreateFavoriteButton(row.transform, "FavoriteButton");
        var (itemIcon, itemTooltip) = CreateCustomItemIcon(row.transform, "ItemIcon");
        RowBinding binding = row.AddComponent<RowBinding>();
        binding.Init(this, btn, badgeText, cnName, idText, itemIcon, itemTooltip, favoriteBtn, favoriteLabel);
        return row;
    }

    private static UITooltip? PrepareIconTooltip(Image? image)
    {
        if (image == null)
        {
            return null;
        }

        image.raycastTarget = true;
        UITooltip tooltip = image.gameObject.GetComponent<UITooltip>() ?? image.gameObject.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        return tooltip;
    }

    private static (Image image, UITooltip tooltip) CreateCustomItemIcon(Transform parent, string name)
    {
        GameObject go = UiBuilder.AddImage(parent, name, Color.clear, stretch: false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(1f, 0.5f);
        rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(42f, 42f);
        rt.anchoredPosition = new Vector2(-160f, 0f);

        Image image = go.GetComponent<Image>();
        image.preserveAspect = true;
        UITooltip tooltip = image.gameObject.AddComponent<UITooltip>();
        tooltip.skipLocale = true;
        return (image, tooltip);
    }

    private (Button button, TextMeshProUGUI label) CreateFavoriteButton(Transform parent, string name)
    {
        GameObject go = UiBuilder.AddImage(parent, name, new Color(1f, 1f, 1f, 0.02f), stretch: false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(1f, 0.5f);
        rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.sizeDelta = new Vector2(28f, 28f);
        rt.anchoredPosition = new Vector2(-10f, 0f);

        Button btn = go.AddComponent<Button>();
        ColorBlock cb = btn.colors;
        cb.normalColor = new Color(1f, 1f, 1f, 0.02f);
        cb.highlightedColor = new Color(1f, 1f, 1f, 0.10f);
        cb.pressedColor = new Color(1f, 1f, 1f, 0.18f);
        cb.selectedColor = cb.normalColor;
        cb.fadeDuration = 0.05f;
        btn.colors = cb;

        TextMeshProUGUI label = UiBuilder.AddTmp(go.transform, "Label", "☆", _cachedFont, 20f, SubTextColor, TextAlignmentOptions.Center);
        label.rectTransform.SetStretch();
        label.raycastTarget = false;
        return (btn, label);
    }

    internal void SpawnEntry(ItemEntry entry)
    {
        int qty = 1;
        if (!int.TryParse(_quantityInput.text, out qty) || qty < 1) qty = 1;
        qty = Mathf.Clamp(qty, 1, 200);
        float dur = Mathf.Clamp01(_durabilitySlider.value);

        int ok = 0;
        int fail = 0;
        for (int i = 0; i < qty; i++)
        {
            if (TrySpawn(entry.Id, dur, _spawnMode)) ok++; else fail++;
        }
        _statusText.text = fail == 0
            ? T($"已生成 {ok} × {entry.DisplayName} ({entry.Id})。", $"Spawned {ok} x {entry.DisplayName} ({entry.Id}).")
            : T($"生成 {ok} 成功 / {fail} 失败：{entry.DisplayName} ({entry.Id})。", $"Spawned {ok}, failed {fail}: {entry.DisplayName} ({entry.Id}).");
    }

    private static bool TrySpawn(string id, float durability, ItemSpawnerPlugin.SpawnMode mode)
    {
        Body? body = null;
        try { body = PlayerCamera.main?.body; } catch { }

        Vector3 basePos;
        if (mode == ItemSpawnerPlugin.SpawnMode.AtMouse)
        {
            if (Camera.main == null) return false;
            basePos = Camera.main.ScreenToWorldPoint(Input.mousePosition);
        }
        else
        {
            if (body == null) return false;
            basePos = body.transform.position + new Vector3(0f, 0.4f, 0f);
        }
        basePos.z = 0f;

        Vector2 jitter = UnityEngine.Random.insideUnitCircle * 0.25f;
        Vector2 spawnPos = (Vector2)basePos + jitter;

        GameObject? prefab = Resources.Load<GameObject>(id);
        if (prefab == null)
        {
            ItemSpawnerPlugin.LoggerShim.Warn($"Resources.Load returned null for '{id}'");
            return false;
        }

        GameObject inst;
        try
        {
            inst = UnityEngine.Object.Instantiate(prefab, spawnPos, Quaternion.identity);
        }
        catch (Exception ex)
        {
            ItemSpawnerPlugin.LoggerShim.Err($"Failed to instantiate '{id}': {ex.Message}");
            return false;
        }

        Item? itemComp = inst.GetComponent<Item>();
        if (itemComp != null)
        {
            try { itemComp.condition = Mathf.Clamp01(durability); } catch { }
        }
        try
        {
            AmmoScript? ammo = inst.GetComponent<AmmoScript>();
            if (ammo != null && ammo.itemType == AmmoScript.AmmoItemType.Magazine)
            {
                ammo.rounds = ammo.maxRounds;
            }
        }
        catch { }

        if (mode == ItemSpawnerPlugin.SpawnMode.AutoPickup && body != null && itemComp != null)
        {
            try { body.AutoPickUpItem(itemComp); }
            catch (Exception ex) { ItemSpawnerPlugin.LoggerShim.Warn($"AutoPickUpItem threw: {ex.Message}"); }
        }
        return true;
    }

    // Match the game's own retro-pixel look: every in-game TMP component uses
    // "Retro Gaming SDF" (or its variants). XTMP adds unifont as a fallback to
    // these, so CJK characters render in matching pixel style.
    private static TMP_FontAsset FindFontAsset()
    {
        // Prefer the exact font the crafting panel actually renders with — if
        // we can read it off a live TMP_Text component, that's the one with
        // XTMP's CJK fallback already attached.
        try
        {
            PlayerCamera? pc = PlayerCamera.main;
            GameObject? cp = pc?.craftingPanel;
            if (cp != null)
            {
                foreach (TMP_Text t in cp.GetComponentsInChildren<TMP_Text>(true))
                {
                    if (t != null && t.font != null) return t.font;
                }
            }
        }
        catch { /* ignore */ }

        TMP_FontAsset[] all = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();

        TMP_FontAsset? Pick(Func<string, bool> matcher)
        {
            foreach (var t in all)
            {
                if (t == null) continue;
                if (matcher(t.name)) return t;
            }
            return null;
        }

        // Best matches in priority order. Try the SDF retro font the game uses
        // for its crafting panel; fall back to the pixel variant; then to any
        // other retro flavor; finally any font at all.
        TMP_FontAsset? f =
            Pick(n => n.Equals("Retro Gaming SDF", StringComparison.OrdinalIgnoreCase))
            ?? Pick(n => n.IndexOf("Retro Gaming SDF", StringComparison.OrdinalIgnoreCase) >= 0)
            ?? Pick(n => n.IndexOf("Retro GamingPix", StringComparison.OrdinalIgnoreCase) >= 0)
            ?? Pick(n => n.IndexOf("Retro Gaming", StringComparison.OrdinalIgnoreCase) >= 0)
            ?? Pick(n => n.IndexOf("LiberationSans", StringComparison.OrdinalIgnoreCase) >= 0)
            ?? Pick(_ => true);

        if (f != null) return f;
        return TMP_Settings.defaultFontAsset!;
    }
}

internal sealed class ItemEntry
{
    public string Id = string.Empty;
    public string DisplayName = string.Empty;
    public string Category = string.Empty;
    public string CategoryLabel = string.Empty;
    public bool IsFavorite;
    public string TooltipName = string.Empty;
    public string TooltipDescription = string.Empty;
    public string SearchKey = string.Empty;
}

[DisallowMultipleComponent]
internal sealed class PanelDrag : MonoBehaviour, IBeginDragHandler, IDragHandler
{
    public RectTransform Target = null!;

    private Vector2 _dragOffset;

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || Target == null)
        {
            return;
        }

        RectTransform? parentRt = Target.parent as RectTransform;
        if (parentRt == null)
        {
            return;
        }

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
        {
            _dragOffset = Target.anchoredPosition - localPoint;
        }
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || Target == null)
        {
            return;
        }

        RectTransform? parentRt = Target.parent as RectTransform;
        if (parentRt == null)
        {
            return;
        }

        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(parentRt, eventData.position, eventData.pressEventCamera, out Vector2 localPoint))
        {
            Target.anchoredPosition = localPoint + _dragOffset;
        }
    }
}

internal sealed class RowBinding : MonoBehaviour
{
    private SpawnerUI _owner = null!;
    private Button _button = null!;
    // Custom-row fields:
    private TextMeshProUGUI? _badge;
    private Image? _badgeImage;
    private TextMeshProUGUI? _name;
    private TextMeshProUGUI? _id;
    private Image? _customItemImg;
    // Cloned-RecipeBox fields:
    private TextMeshProUGUI? _clonedName;
    private TextMeshProUGUI? _clonedAux;
    private Image? _clonedItemImg;
    private UITooltip? _itemTooltip;
    private TextMeshProUGUI? _favoriteLabel;
    private bool _isCloned;
    private ItemEntry? _entry;

    public void Init(SpawnerUI owner, Button button, TextMeshProUGUI badge, TextMeshProUGUI name, TextMeshProUGUI id, Image itemImg, UITooltip itemTooltip, Button favoriteButton, TextMeshProUGUI favoriteLabel)
    {
        _owner = owner;
        _button = button;
        _badge = badge;
        _badgeImage = badge.transform.parent.GetComponent<Image>();
        _name = name;
        _id = id;
        _customItemImg = itemImg;
        _itemTooltip = itemTooltip;
        _favoriteLabel = favoriteLabel;
        _isCloned = false;
        favoriteButton.onClick.AddListener(OnFavoriteClick);
        _button.onClick.AddListener(OnClick);
    }

    public void InitCloned(SpawnerUI owner, Button button, TextMeshProUGUI? nameText, TextMeshProUGUI? auxText, Image? itemImg, UITooltip? itemTooltip, Button favoriteButton, TextMeshProUGUI favoriteLabel)
    {
        _owner = owner;
        _button = button;
        _clonedName = nameText;
        _clonedAux = auxText;
        _clonedItemImg = itemImg;
        _itemTooltip = itemTooltip;
        _favoriteLabel = favoriteLabel;
        _isCloned = true;
        favoriteButton.onClick.AddListener(OnFavoriteClick);
        _button.onClick.AddListener(OnClick);
    }

    public void Bind(ItemEntry entry, int rowIndex)
    {
        _entry = entry;
        RefreshFavoriteVisual();
        RefreshTooltip();
        if (_isCloned)
        {
            if (_clonedName != null)
            {
                _clonedName.text = entry.DisplayName;
                _clonedName.color = Color.white;
            }
            if (_clonedAux != null)
            {
                // The slot is the game's INT-level label; we don't have an INT
                // level, but the player still wants to see the English id, so
                // surface it here in dim grey.
                _clonedAux.text = entry.Id;
                _clonedAux.color = new Color(0.6f, 0.6f, 0.65f, 1f);
                _clonedAux.fontSize = 11f;
            }
            if (_clonedItemImg != null)
            {
                Sprite? icon = SpawnerUI.GetItemSprite(entry.Id);
                if (icon != null)
                {
                    _clonedItemImg.sprite = icon;
                    _clonedItemImg.color = Color.white;
                    _clonedItemImg.enabled = true;
                }
                else
                {
                    _clonedItemImg.enabled = false;
                }
            }
            return;
        }

        // Custom-row path.
        if (_badge != null) _badge.text = entry.CategoryLabel;
        if (_badgeImage != null)
        {
            _badgeImage.color = SpawnerUI.GetCategoryColor(entry.Category);
        }
        if (_name != null) _name.text = entry.DisplayName;
        if (_id != null) _id.text = entry.Id;
        if (_customItemImg != null)
        {
            Sprite? icon = SpawnerUI.GetItemSprite(entry.Id);
            if (icon != null)
            {
                _customItemImg.sprite = icon;
                _customItemImg.color = Color.white;
                _customItemImg.enabled = true;
                _customItemImg.rectTransform.sizeDelta = PlayerCamera.ImageSizeDelta(icon.texture, 3f, 42f);
            }
            else
            {
                _customItemImg.enabled = false;
            }
        }
    }

    private void RefreshTooltip()
    {
        if (_itemTooltip == null || _entry == null)
        {
            return;
        }

        _itemTooltip.skipLocale = true;
        _itemTooltip.tipName = _entry.TooltipName;
        _itemTooltip.tipDesc = _entry.TooltipDescription;
    }

    private void RefreshFavoriteVisual()
    {
        if (_favoriteLabel == null || _entry == null)
        {
            return;
        }

        _favoriteLabel.text = _entry.IsFavorite ? "★" : "☆";
        _favoriteLabel.color = SpawnerUI.GetFavoriteColor(_entry.IsFavorite);
        _favoriteLabel.SetAllDirty();
    }

    internal void RefreshFavoriteIfId(string itemId)
    {
        if (_entry != null && _entry.Id == itemId)
        {
            RefreshFavoriteVisual();
        }
    }

    private void OnFavoriteClick()
    {
        if (_entry == null) return;
        _owner.ToggleFavorite(_entry.Id);
    }

    private void OnClick()
    {
        if (_entry == null) return;
        _owner.SpawnEntry(_entry);
    }
}

// -----------------------------------------------------------------------------
// UI helpers - tiny wrappers around the boilerplate required to build UGUI
// hierarchies from code. Nothing magical, just deduplication.
// -----------------------------------------------------------------------------

internal static class UiBuilder
{
    public static GameObject AddImage(Transform parent, string name, Color color, bool stretch)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        Image img = go.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = true;
        if (stretch) rt.SetStretch();
        return go;
    }

    public static TextMeshProUGUI AddTmp(Transform parent, string name, string text, TMP_FontAsset? font, float size, Color color, TextAlignmentOptions align)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.text = text;
        t.enableWordWrapping = false;
        t.overflowMode = TextOverflowModes.Ellipsis;
        t.raycastTarget = false;
        return t;
    }

    public static TMP_InputField AddInputField(Transform parent, string name, string placeholder, TMP_FontAsset? font, float size)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        Image bg = go.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.05f, 0.07f, 1f);

        TMP_InputField input = go.AddComponent<TMP_InputField>();
        input.interactable = true;
        input.shouldHideMobileInput = false;

        // Text area child (required by TMP_InputField).
        GameObject textArea = new("TextArea");
        textArea.transform.SetParent(go.transform, false);
        RectTransform textAreaRt = textArea.AddComponent<RectTransform>();
        textAreaRt.SetStretch();
        textAreaRt.offsetMin = new Vector2(8f, 4f);
        textAreaRt.offsetMax = new Vector2(-8f, -4f);
        RectMask2D mask = textArea.AddComponent<RectMask2D>();

        // Placeholder.
        TextMeshProUGUI placeholderTmp = AddTmp(textArea.transform, "Placeholder", placeholder, font, size, new Color(0.5f, 0.5f, 0.55f, 1f), TextAlignmentOptions.MidlineLeft);
        placeholderTmp.rectTransform.SetStretch();

        // Caret/text.
        TextMeshProUGUI textTmp = AddTmp(textArea.transform, "Text", "", font, size, new Color(1f, 1f, 1f, 1f), TextAlignmentOptions.MidlineLeft);
        textTmp.rectTransform.SetStretch();

        input.textViewport = textAreaRt;
        input.textComponent = textTmp;
        input.placeholder = placeholderTmp;
        input.fontAsset = font;
        input.pointSize = size;
        input.caretColor = Color.white;
        input.caretWidth = 2;
        input.selectionColor = new Color(0.3f, 0.6f, 0.9f, 0.5f);
        input.lineType = TMP_InputField.LineType.SingleLine;

        return input;
    }

    public static Scrollbar AddVerticalScrollbar(Transform parent, string name)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(1f, 0f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.sizeDelta = new Vector2(12f, 0f);
        rt.anchoredPosition = Vector2.zero;
        Image bg = go.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.05f, 0.08f, 0.75f);

        GameObject slidingArea = new("SlidingArea");
        slidingArea.transform.SetParent(go.transform, false);
        RectTransform slidingAreaRt = slidingArea.AddComponent<RectTransform>();
        slidingAreaRt.anchorMin = Vector2.zero;
        slidingAreaRt.anchorMax = Vector2.one;
        slidingAreaRt.offsetMin = new Vector2(2f, 2f);
        slidingAreaRt.offsetMax = new Vector2(-2f, -2f);
        slidingAreaRt.pivot = new Vector2(0.5f, 0.5f);

        GameObject handle = new("Handle");
        handle.transform.SetParent(slidingArea.transform, false);
        RectTransform handleRt = handle.AddComponent<RectTransform>();
        handleRt.anchorMin = Vector2.zero;
        handleRt.anchorMax = Vector2.one;
        handleRt.offsetMin = Vector2.zero;
        handleRt.offsetMax = Vector2.zero;
        Image handleImg = handle.AddComponent<Image>();
        handleImg.color = new Color(0.55f, 0.58f, 0.65f, 0.95f);

        Scrollbar scrollbar = go.AddComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;
        scrollbar.handleRect = handleRt;
        scrollbar.targetGraphic = handleImg;
        ColorBlock cb = scrollbar.colors;
        cb.normalColor = new Color(0.55f, 0.58f, 0.65f, 0.95f);
        cb.highlightedColor = new Color(0.75f, 0.78f, 0.85f, 1f);
        cb.pressedColor = new Color(0.85f, 0.88f, 0.95f, 1f);
        cb.fadeDuration = 0.08f;
        scrollbar.colors = cb;
        return scrollbar;
    }

    public static Slider AddSlider(Transform parent, string name, float min, float max, float value)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<RectTransform>();
        go.AddComponent<LayoutElement>();
        Image bg = go.AddComponent<Image>();
        bg.color = new Color(0.05f, 0.05f, 0.07f, 1f);

        Slider slider = go.AddComponent<Slider>();
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = false;

        GameObject fillArea = new("FillArea");
        fillArea.transform.SetParent(go.transform, false);
        RectTransform fillAreaRt = fillArea.AddComponent<RectTransform>();
        fillAreaRt.anchorMin = new Vector2(0f, 0.25f);
        fillAreaRt.anchorMax = new Vector2(1f, 0.75f);
        fillAreaRt.offsetMin = new Vector2(6f, 0f);
        fillAreaRt.offsetMax = new Vector2(-12f, 0f);

        GameObject fill = new("Fill");
        fill.transform.SetParent(fillArea.transform, false);
        RectTransform fillRt = fill.AddComponent<RectTransform>();
        fillRt.SetStretch();
        Image fillImg = fill.AddComponent<Image>();
        fillImg.color = new Color(0.30f, 0.65f, 0.95f, 1f);
        slider.fillRect = fillRt;

        GameObject handleArea = new("HandleArea");
        handleArea.transform.SetParent(go.transform, false);
        RectTransform handleAreaRt = handleArea.AddComponent<RectTransform>();
        handleAreaRt.SetStretch();

        GameObject handle = new("Handle");
        handle.transform.SetParent(handleArea.transform, false);
        RectTransform handleRt = handle.AddComponent<RectTransform>();
        handleRt.sizeDelta = new Vector2(14f, 0f);
        Image handleImg = handle.AddComponent<Image>();
        handleImg.color = new Color(0.9f, 0.9f, 0.9f, 1f);
        slider.handleRect = handleRt;
        slider.targetGraphic = handleImg;

        slider.value = value;
        return slider;
    }

    public static ((Button button, int value)[] buttons, LayoutElement group) AddSegmentedButtons(Transform parent, string name, TMP_FontAsset? font, (string label, int value)[] entries, bool vertical = false, float buttonHeight = 0f)
    {
        GameObject go = new(name);
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        LayoutElement le = go.AddComponent<LayoutElement>();
        if (vertical)
        {
            VerticalLayoutGroup vlg = go.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 6f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
        }
        else
        {
            HorizontalLayoutGroup hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
        }

        var result = new (Button, int)[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            GameObject btnGo = AddImage(go.transform, "Btn" + i, new Color(0.18f, 0.18f, 0.22f, 1f), stretch: false);
            LayoutElement btnLe = btnGo.AddComponent<LayoutElement>();
            if (buttonHeight > 0f)
            {
                btnLe.preferredHeight = buttonHeight;
                btnLe.minHeight = buttonHeight;
            }
            Button btn = btnGo.AddComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.highlightedColor = new Color(0.35f, 0.50f, 0.65f, 1f);
            btn.colors = cb;
            TextMeshProUGUI t = AddTmp(btnGo.transform, "Label", entries[i].label, font, 13f, new Color(0.92f, 0.92f, 0.94f, 1f), TextAlignmentOptions.Center);
            t.rectTransform.SetStretch();
            result[i] = (btn, entries[i].value);
        }
        return (result, le);
    }
}

internal static class RectTransformExtensions
{
    public static void SetStretch(this RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}

internal static class ComponentExtensions
{
    public static LayoutElement GetOrAddLayoutElement(this Component component)
    {
        return component.gameObject.GetComponent<LayoutElement>()
            ?? component.gameObject.AddComponent<LayoutElement>();
    }
}

internal static class TmpExtensions
{
    public static void MarkLayoutHeight(this TextMeshProUGUI t, float h)
    {
        LayoutElement le = t.gameObject.GetComponent<LayoutElement>() ?? t.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = h;
    }
}
