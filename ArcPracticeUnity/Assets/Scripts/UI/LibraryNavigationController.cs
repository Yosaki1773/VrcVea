using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ArcPractice.Gameplay3D;
using ArcPractice.Library;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace ArcPractice.UI
{
    /// <summary>
    /// Stage 4 full Song Select, 403x717 Vertical Pack Cover &amp; Category Manager,
    /// Global Background / Track Theme Override UI (with 6K replacement compatibility),
    /// strictly separated ZIP / Folder native pickers, Inbox scanner, single-step Undo,
    /// and Sandbox path copy for iPadOS Files / Filza — styled in Arcaea's 2x SDF crystal-glass visual language.
    /// </summary>
    public sealed class LibraryNavigationController : MonoBehaviour
    {
        public enum LibraryTab
        {
            SongSelect,
            PackManager,
            ThemeOverrides
        }

        private PracticeGameplayController _gameplay;
        private LibraryRepository _repository;
        private BatchPackImporter _importer;
        private PackCoverManager _coverManager;
        private readonly Dictionary<string, Texture2D> _coverTextureCache = new Dictionary<string, Texture2D>(StringComparer.OrdinalIgnoreCase);

        private GameObject _rootGo;
        private RawImage _bgPhotoImage;
        private AspectRatioFitter _bgPhotoFitter;
        private Font _cjkFont;
        private Font _titleFont;
        private Font _numFont;

        private LibraryTab _activeTab = LibraryTab.SongSelect;
        private string _selectedCategoryId = "all";
        private string _selectedPackId = "all";
        private string _bgFilter = "";
        private bool _isBusy;

        private Text _statusBannerText;
        private Button _undoButton;
        private Image _undoButtonImg;
        private Text _undoButtonText;
        private Image _tabSongImg;
        private Image _tabPackImg;
        private Image _tabThemeImg;
        private Image _tabSongPip;
        private Image _tabPackPip;
        private Image _tabThemePip;

        private RectTransform _contentHost;
        private GameObject _modalRoot;
        private Text _modalTitleText;
        private InputField _modalInput;
        private Action<string> _modalConfirmAction;

        public LibraryRepository Repository => _repository;
        public PackCoverManager CoverManager => _coverManager;
        public bool IsOpen => _rootGo != null && _rootGo.activeSelf;

        public void AttachToGameplay(PracticeGameplayController gameplay)
        {
            _gameplay = gameplay;
            if (_gameplay == null) return;

            string libRoot = Path.Combine(Application.persistentDataPath, "ArcPracticeLibrary");
            _repository = new LibraryRepository(libRoot);
            _coverManager = new PackCoverManager(_repository.PackCoversDirectory);
            _importer = new BatchPackImporter(
                _repository,
                dynamicBackgroundNamesProvider: () => CollectBundledBackgroundNames());

            SeedWorkspaceSamplePacksIfEmpty();

            _gameplay.ExitToLibraryRequested += OpenLibrary;

            _cjkFont = _gameplay.Hud.CjkFallbackFont;
            _titleFont = _gameplay.Hud.TitleFont;
            _numFont = Resources.Load<Font>("Fonts/Exo-SemiBold") ?? Resources.Load<Font>("Fonts/Exo-Regular") ?? _titleFont ?? _cjkFont;
            BuildUi(_gameplay.Hud.HudCanvas.transform);
            _rootGo.SetActive(false);
        }

        public void OpenLibrary()
        {
            if (_rootGo == null) return;
            _gameplay.EnterLibraryIdleMode();
            RefreshBackgroundTexture();
            _rootGo.SetActive(true);
            _rootGo.transform.SetAsLastSibling();
            RefreshCurrentTab();
        }

        public void CloseLibraryAndResumeGameplay()
        {
            if (_rootGo == null) return;
            if (!_gameplay.HasLoadedChart)
            {
                SetStatus("请先选择一首谱面或导入曲包后再开始游玩");
                return;
            }
            _rootGo.SetActive(false);
            _gameplay.RefreshActiveThemeOverride();
            _gameplay.RestartPlayback();
        }

        public void SwitchTab(LibraryTab tab)
        {
            _activeTab = tab;
            RefreshCurrentTab();
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.lKey.wasPressedThisFrame)
            {
                if (UnityEngine.EventSystems.EventSystem.current != null
                    && UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject != null
                    && UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject.GetComponent<InputField>() != null)
                    return;

                if (IsOpen) CloseLibraryAndResumeGameplay();
                else OpenLibrary();
            }
        }

        private void SeedWorkspaceSamplePacksIfEmpty()
        {
            string workspaceRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
            if (_repository.Songlist.Songs.Count == 0)
            {
                try
                {
                    string[] candidatePacks = { "- Final Verdict", "- Rotaeno", "- Absolute Nihil" };
                    for (int i = 0; i < candidatePacks.Length; i++)
                    {
                        string p = Path.Combine(workspaceRoot, candidatePacks[i]);
                        if (Directory.Exists(p))
                        {
                            try { _importer.ImportExternalPath(p); }
                            catch (Exception ex) { Debug.LogWarning($"[LibraryNavigationController] Skip seed '{candidatePacks[i]}': {ex.Message}"); }
                        }
                    }
                }
                catch { }
            }

            EnrichSeededMetadataFromWorkspaceSonglist(workspaceRoot);
        }

        private void EnrichSeededMetadataFromWorkspaceSonglist(string workspaceRoot)
        {
            string wsSonglist = Path.Combine(workspaceRoot, "songlist");
            if (!File.Exists(wsSonglist)) return;
            try
            {
                var refDoc = SonglistDocument.Parse(File.ReadAllBytes(wsSonglist));
                var byId = new Dictionary<string, SongEntry>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < refDoc.Songs.Count; i++)
                {
                    var entry = refDoc.Songs[i];
                    if (string.IsNullOrEmpty(entry.Id)) continue;
                    byId[entry.Id] = entry;
                    // Also index normalized suffix (e.g. "epilogue_callimakarma" -> "callimakarma", "tastify" -> "testify")
                    int us = entry.Id.IndexOf('_');
                    if (us > 0 && us + 1 < entry.Id.Length)
                    {
                        string suffix = entry.Id.Substring(us + 1);
                        if (!byId.ContainsKey(suffix)) byId[suffix] = entry;
                    }
                }

                bool changed = false;
                for (int i = 0; i < _repository.Songlist.Songs.Count; i++)
                {
                    var s = _repository.Songlist.Songs[i];
                    if (s == null || !string.Equals(s.Artist, "Unknown Artist", StringComparison.OrdinalIgnoreCase))
                        continue;

                    SongEntry meta = FindMatchingSongMetadata(s.Id, byId);
                    if (meta == null) continue;

                    s.TitleLocalized = new Dictionary<string, string>(meta.TitleLocalized, StringComparer.Ordinal);
                    s.Artist = meta.Artist;
                    s.Bpm = meta.Bpm;
                    s.BpmBase = meta.BpmBase;
                    s.Side = meta.Side;
                    if (!string.IsNullOrEmpty(meta.Bg)) s.Bg = meta.Bg;
                    if (meta.Difficulties != null && meta.Difficulties.Count > 0)
                    {
                        var diffs = new List<DifficultyEntry>(meta.Difficulties.Count);
                        for (int d = 0; d < meta.Difficulties.Count; d++)
                            diffs.Add(meta.Difficulties[d].Clone());
                        s.Difficulties = diffs;
                    }
                    changed = true;
                }
                if (changed) _repository.SaveToDisk();
            }
            catch { }
        }

        private static SongEntry FindMatchingSongMetadata(string songId, Dictionary<string, SongEntry> byId)
        {
            if (string.IsNullOrEmpty(songId)) return null;
            if (byId.TryGetValue(songId, out var direct)) return direct;

            int us = songId.IndexOf('_');
            if (us > 0 && us + 1 < songId.Length)
            {
                string suffix = songId.Substring(us + 1);
                if (byId.TryGetValue(suffix, out var bySuffix)) return bySuffix;
                if (string.Equals(suffix, "testify", StringComparison.OrdinalIgnoreCase) && byId.TryGetValue("tastify", out var byTastify))
                    return byTastify;
            }
            return null;
        }

        private HashSet<string> CollectBundledBackgroundNames()
        {
            var set = new HashSet<string>(ZipChartImporter.DefaultBuiltInBackgrounds, StringComparer.OrdinalIgnoreCase);
            string bgDir = Path.Combine(Application.streamingAssetsPath, "BundledSkinAssets", "img", "bg", "1080");
            if (Directory.Exists(bgDir))
            {
                foreach (string f in Directory.GetFiles(bgDir))
                {
                    string ext = Path.GetExtension(f);
                    if (!ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string stem = Path.GetFileNameWithoutExtension(f);
                    if (!stem.EndsWith("_clear", StringComparison.OrdinalIgnoreCase))
                        set.Add(stem);
                }
            }
            return set;
        }

        private void RefreshBackgroundTexture()
        {
            if (_bgPhotoImage == null || _gameplay == null || _gameplay.SkinManager == null) return;
            // Authentic Arcaea Song Select pearlescent crystal background (Image #14)
            string bgPath = _gameplay.SkinManager.AssetPath("img/1080/bg_select_light.jpg")
                ?? _gameplay.SkinManager.AssetPath("img/1080/bg_select_dark.jpg")
                ?? _gameplay.SkinManager.AssetPath("img/bg/1080/base_light.jpg");
            var tex = !string.IsNullOrEmpty(bgPath)
                ? _gameplay.TextureLoader.LoadTexture(bgPath, TextureWrapMode.Clamp, false)
                : null;
            if (tex != null)
            {
                _bgPhotoImage.texture = tex;
                _bgPhotoImage.color = new Color(0.96f, 0.95f, 0.99f, 1f);
                if (_bgPhotoFitter != null && tex.height > 0)
                    _bgPhotoFitter.aspectRatio = (float)tex.width / tex.height;
            }
        }

        private void BuildUi(Transform canvasRoot)
        {
            var rootRect = CreateRect(canvasRoot, "LibraryNavigationRoot", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _rootGo = rootRect.gameObject;

            // Authentic Arcaea Song Select pearlescent light crystal background (Image #14)
            var bgMask = CreateRect(rootRect, "LibraryBgMask", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            bgMask.gameObject.AddComponent<RectMask2D>();
            var bgPhotoRect = CreateRect(bgMask, "LibraryBgPhoto", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _bgPhotoImage = bgPhotoRect.gameObject.AddComponent<RawImage>();
            _bgPhotoImage.color = new Color(0.86f, 0.85f, 0.92f, 1f);
            _bgPhotoImage.raycastTarget = true;
            _bgPhotoFitter = bgPhotoRect.gameObject.AddComponent<AspectRatioFitter>();
            _bgPhotoFitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            _bgPhotoFitter.aspectRatio = 16f / 9f;

            var veil = CreateRect(rootRect, "CrystalVeil", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var veilImg = veil.gameObject.AddComponent<Image>();
            veilImg.color = new Color(0.94f, 0.92f, 0.98f, 0.24f);
            veilImg.raycastTarget = false;

            // Frosted Pearlescent Top Header Bar (matching Image #14 top bar with dark plum typography & crystal chips)
            var header = CreateRect(rootRect, "TopHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 66f));
            var headerBg = header.gameObject.AddComponent<Image>();
            headerBg.color = new Color(0.95f, 0.94f, 0.99f, 0.90f);
            var headerRule = CreateRect(header, "BottomRule", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0.5f, 0f), Vector2.zero, new Vector2(0f, 2f));
            headerRule.gameObject.AddComponent<Image>().color = new Color(0.46f, 0.38f, 0.64f, 0.45f);

            // Brand emblem with crystal magenta-violet diamond pip
            var brandPip = CreateRect(header, "BrandPip", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(22f, 0f), new Vector2(13f, 13f));
            var brandPipImg = brandPip.gameObject.AddComponent<Image>();
            brandPipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            brandPipImg.color = new Color(0.52f, 0.26f, 0.62f, 1f);

            var brand = CreateText(header, "Brand", "ARC PRACTICE", _numFont, 20, TextAnchor.MiddleLeft, new Color(0.20f, 0.16f, 0.30f, 1f));
            SetAnchored(brand.rectTransform, 0f, 0.5f, 0f, 0.5f, 36f, 9f, 180f, 30f);

            var brandSub = CreateText(header, "BrandSub", "楽曲選択 · 曲库中心", _cjkFont, 12, TextAnchor.MiddleLeft, new Color(0.42f, 0.36f, 0.56f, 0.94f));
            SetAnchored(brandSub.rectTransform, 0f, 0.5f, 0f, 0.5f, 36f, -13f, 160f, 22f);

            // Left-Anchored Navigation Tabs
            var tabsGroup = CreateRect(header, "TabsGroup", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(214f, 0f), new Vector2(360f, 44f));
            var tabsHlg = tabsGroup.gameObject.AddComponent<HorizontalLayoutGroup>();
            tabsHlg.spacing = 8f;
            tabsHlg.childControlWidth = false;
            tabsHlg.childControlHeight = false;
            tabsHlg.childAlignment = TextAnchor.MiddleLeft;

            CreateNavTabButton(tabsGroup, "选曲游玩", 112f, out _tabSongImg, out _tabSongPip, () => SwitchTab(LibraryTab.SongSelect));
            CreateNavTabButton(tabsGroup, "曲包封面", 112f, out _tabPackImg, out _tabPackPip, () => SwitchTab(LibraryTab.PackManager));
            CreateNavTabButton(tabsGroup, "主题替换", 112f, out _tabThemeImg, out _tabThemePip, () => SwitchTab(LibraryTab.ThemeOverrides));

            // Right-Anchored Action Chips (responsive on 4:3 iPad & 16:9 / 19.5:9!)
            var actionsGroup = CreateRect(header, "ActionsGroup", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-16f, 0f), new Vector2(616f, 42f));
            var actHlg = actionsGroup.gameObject.AddComponent<HorizontalLayoutGroup>();
            actHlg.spacing = 6f;
            actHlg.childControlWidth = false;
            actHlg.childControlHeight = false;
            actHlg.childAlignment = TextAnchor.MiddleRight;

            CreateToolbarChip(actionsGroup, "导入 ZIP", 88f, false, OnImportZipClicked);
            CreateToolbarChip(actionsGroup, "导入文件夹", 98f, false, OnImportFolderClicked);
            CreateToolbarChip(actionsGroup, "扫描 Inbox", 96f, false, OnScanInboxClicked);

            var undoRect = CreateRect(actionsGroup, "UndoBtn", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(72f, 38f));
            _undoButtonImg = undoRect.gameObject.AddComponent<Image>();
            _undoButtonImg.sprite = HexagonUiFactory.GetMiniChipSprite();
            _undoButtonImg.type = Image.Type.Sliced;
            _undoButton = undoRect.gameObject.AddComponent<Button>();
            _undoButton.onClick.AddListener(OnUndoClicked);
            _undoButtonText = CreateText(undoRect, "Label", "撤销", _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            AddShadow(_undoButtonText);
            StretchFull(_undoButtonText.rectTransform);

            CreateToolbarChip(actionsGroup, "复制路径", 84f, false, OnCopySandboxPath);
            CreateToolbarChip(actionsGroup, "返回游玩", 92f, true, CloseLibraryAndResumeGameplay);

            // Sleek Dark-Plum Status Feedback Ribbon (high contrast over pearlescent crystal background)
            var statusBar = CreateRect(rootRect, "StatusStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -66f), new Vector2(0f, 32f));
            statusBar.gameObject.AddComponent<Image>().color = new Color(0.18f, 0.14f, 0.30f, 0.86f);
            var statusPip = CreateRect(statusBar, "StatusPip", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(22f, 0f), new Vector2(7f, 7f));
            var statusPipImg = statusPip.gameObject.AddComponent<Image>();
            statusPipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            statusPipImg.color = new Color(0.70f, 0.90f, 1f, 0.95f);

            _statusBannerText = CreateText(statusBar, "StatusText", "就绪 · 点击右侧菱形难度开始游玩 · 按住曲目横条向右滑动可置顶或删除", _cjkFont, 13, TextAnchor.MiddleLeft, new Color(0.92f, 0.94f, 1f, 0.96f));
            _statusBannerText.rectTransform.anchorMin = new Vector2(0f, 0f);
            _statusBannerText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _statusBannerText.rectTransform.offsetMin = new Vector2(34f, 0f);
            _statusBannerText.rectTransform.offsetMax = new Vector2(-20f, 0f);

            // Dynamic Content Area
            _contentHost = CreateRect(rootRect, "ContentHost", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _contentHost.offsetMin = new Vector2(16f, 14f);
            _contentHost.offsetMax = new Vector2(-16f, -106f);

            BuildTextInputModal(rootRect);
            RefreshBackgroundTexture();
        }

        private void BuildTextInputModal(Transform parent)
        {
            var modal = CreateRect(parent, "InputModal", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _modalRoot = modal.gameObject;
            modal.gameObject.AddComponent<Image>().color = new Color(0.03f, 0.02f, 0.08f, 0.68f);

            var box = CreateRect(modal, "Box", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(490f, 224f));
            var boxImg = box.gameObject.AddComponent<Image>();
            boxImg.sprite = HexagonUiFactory.GetGlassPanelSprite();
            boxImg.type = Image.Type.Sliced;

            var mHead = CreateRect(box, "ModalHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -2f), new Vector2(-4f, 48f));
            var mHeadImg = mHead.gameObject.AddComponent<Image>();
            mHeadImg.sprite = HexagonUiFactory.GetHeaderBarSprite();
            mHeadImg.type = Image.Type.Sliced;

            _modalTitleText = CreateText(mHead, "Title", "新建名称", _cjkFont, 19, TextAnchor.MiddleCenter, Color.white);
            AddShadow(_modalTitleText);
            StretchFull(_modalTitleText.rectTransform);

            var inRect = CreateRect(box, "Input", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 4f), new Vector2(410f, 44f));
            var inBg = inRect.gameObject.AddComponent<Image>();
            inBg.sprite = HexagonUiFactory.GetInputFieldSprite();
            inBg.type = Image.Type.Sliced;
            var inTxt = CreateText(inRect, "Text", "", _cjkFont, 17, TextAnchor.MiddleLeft, Color.white);
            inTxt.rectTransform.anchorMin = Vector2.zero;
            inTxt.rectTransform.anchorMax = Vector2.one;
            inTxt.rectTransform.offsetMin = new Vector2(14f, 0f);
            inTxt.rectTransform.offsetMax = new Vector2(-14f, 0f);
            _modalInput = inRect.gameObject.AddComponent<InputField>();
            _modalInput.textComponent = inTxt;

            CreateHexActionButton(box, "取消", new Vector2(-106f, -72f), new Vector2(176f, 46f), false, () => _modalRoot.SetActive(false));
            CreateHexActionButton(box, "确定", new Vector2(106f, -72f), new Vector2(176f, 46f), true, () =>
            {
                string val = _modalInput.text?.Trim();
                _modalRoot.SetActive(false);
                if (!string.IsNullOrEmpty(val)) _modalConfirmAction?.Invoke(val);
            });

            _modalRoot.SetActive(false);
        }

        private void ShowTextPrompt(string title, string initialValue, Action<string> onConfirm)
        {
            _modalTitleText.text = title;
            _modalInput.text = initialValue ?? string.Empty;
            _modalConfirmAction = onConfirm;
            _modalRoot.SetActive(true);
            _modalRoot.transform.SetAsLastSibling();
            _modalInput.ActivateInputField();
        }

        private void RefreshCurrentTab()
        {
            if (_contentHost == null) return;
            for (int i = _contentHost.childCount - 1; i >= 0; i--)
                Destroy(_contentHost.GetChild(i).gameObject);

            ApplyTabVisual(_tabSongImg, _tabSongPip, _activeTab == LibraryTab.SongSelect);
            ApplyTabVisual(_tabPackImg, _tabPackPip, _activeTab == LibraryTab.PackManager);
            ApplyTabVisual(_tabThemeImg, _tabThemePip, _activeTab == LibraryTab.ThemeOverrides);

            _undoButton.interactable = _repository.CanUndoLastChange;
            _undoButtonImg.color = _repository.CanUndoLastChange ? Color.white : new Color(0.65f, 0.65f, 0.72f, 0.50f);
            _undoButtonText.color = _repository.CanUndoLastChange ? Color.white : new Color(0.68f, 0.68f, 0.78f, 0.55f);

            switch (_activeTab)
            {
                case LibraryTab.SongSelect:
                    RenderSongSelectTab();
                    break;
                case LibraryTab.PackManager:
                    RenderPackManagerTab();
                    break;
                case LibraryTab.ThemeOverrides:
                    RenderThemeOverridesTab();
                    break;
            }
        }

        private static void ApplyTabVisual(Image bg, Image pip, bool active)
        {
            if (bg != null) bg.sprite = active ? HexagonUiFactory.GetMiniChipActiveSprite() : HexagonUiFactory.GetMiniChipSprite();
            if (pip != null) pip.color = active ? new Color(0.68f, 0.95f, 1f, 1f) : new Color(0.70f, 0.66f, 0.86f, 0.35f);
        }

        // MARK: - Tab 1: Song Select

        private void RenderSongSelectTab()
        {
            // Left Sidebar: Chamfered Crystal Pack Filter
            CreateCrystalScrollList(_contentHost, "PackSidebar", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(246f, 0f), out var sideContent);

            AddSidebarSectionLabel(sideContent, "PACKS  曲包筛选");
            AddSidebarRow(sideContent, "全部歌曲", _repository.Songlist.Songs.Count.ToString(), _selectedPackId == "all", () => { _selectedPackId = "all"; RefreshCurrentTab(); });
            for (int i = 0; i < _repository.Packlist.Packs.Count; i++)
            {
                var p = _repository.Packlist.Packs[i];
                int count = CountSongsInPack(p.Id);
                string pid = p.Id;
                AddSidebarRow(sideContent, p.DisplayName, count.ToString(), _selectedPackId == pid, () => { _selectedPackId = pid; RefreshCurrentTab(); });
            }

            // Right Main Scrollable Crystal Song Cards (Pinned songs sorted to top!)
            SwipeableSongRow.CloseAnyOpenRow();
            CreateCrystalScrollList(_contentHost, "SongListScroll", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(258f, 0f), Vector2.zero, out var songContent);

            var filteredSongs = new List<SongEntry>();
            for (int i = 0; i < _repository.Songlist.Songs.Count; i++)
            {
                var song = _repository.Songlist.Songs[i];
                if (_selectedPackId != "all" && !string.Equals(song.Set, _selectedPackId, StringComparison.OrdinalIgnoreCase))
                    continue;
                filteredSongs.Add(song);
            }

            // Show pinned songs first while preserving relative order
            for (int pass = 0; pass < 2; pass++)
            {
                bool wantPinned = pass == 0;
                for (int i = 0; i < filteredSongs.Count; i++)
                {
                    if (filteredSongs[i].IsPinned != wantPinned) continue;
                    BuildSongCardRow(songContent, filteredSongs[i]);
                }
            }

            if (filteredSongs.Count == 0)
            {
                var empty = CreateText(songContent, "EmptyHint", "当前曲包暂无谱面 · 可点击顶部「导入 ZIP」「导入文件夹」或「扫描 Inbox」导入", _cjkFont, 17, TextAnchor.MiddleCenter, new Color(0.92f, 0.90f, 1f, 0.96f));
                AddShadow(empty);
                var le = empty.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 96f;
            }
        }

        private int CountSongsInPack(string packId)
        {
            int count = 0;
            for (int s = 0; s < _repository.Songlist.Songs.Count; s++)
                if (string.Equals(_repository.Songlist.Songs[s].Set, packId, StringComparison.OrdinalIgnoreCase)) count++;
            return count;
        }

        private void BuildSongCardRow(Transform parent, SongEntry song)
        {
            const float rowHeight = 104f;
            const float drawerWidth = 192f;
            string songId = song.Id;
            string songDir = _repository.GetSongDirectory(songId);

            // Clipped outer container holding (1) hidden left swipe action drawer + (2) sliding foreground song card
            var containerGo = new GameObject("Song_" + songId);
            containerGo.transform.SetParent(parent, false);
            var containerRect = containerGo.AddComponent<RectTransform>();
            containerGo.AddComponent<RectMask2D>();
            var le = containerGo.AddComponent<LayoutElement>();
            le.preferredHeight = rowHeight;
            le.flexibleWidth = 1f;

            // 1. Underlay Left Action Drawer (hidden behind card; revealed when swiping the song strip right!)
            var drawerRect = CreateRect(containerGo.transform, "SwipeActionDrawer",
                new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f),
                new Vector2(4f, 0f), new Vector2(drawerWidth - 8f, -8f));
            var drawerBg = drawerRect.gameObject.AddComponent<Image>();
            drawerBg.sprite = HexagonUiFactory.GetInputFieldSprite();
            drawerBg.type = Image.Type.Sliced;
            drawerBg.color = new Color(0.14f, 0.11f, 0.24f, 0.92f);

            // Pin / Unpin action button (left slot)
            var pinRect = CreateRect(drawerRect, "BtnPinSong",
                new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(6f, 0f), new Vector2(84f, 78f));
            var pinImg = pinRect.gameObject.AddComponent<Image>();
            pinImg.sprite = HexagonUiFactory.GetMiniChipActiveSprite();
            pinImg.type = Image.Type.Sliced;
            pinImg.color = song.IsPinned
                ? new Color(0.42f, 0.78f, 1.00f, 0.98f)
                : new Color(1.00f, 0.80f, 0.34f, 0.98f);
            pinRect.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                try
                {
                    bool nowPinned = _repository.TogglePinSong(songId);
                    SetStatus(nowPinned
                        ? $"已置顶歌曲「{song.DisplayTitle}」"
                        : $"已取消置顶「{song.DisplayTitle}」");
                    RefreshCurrentTab();
                }
                catch (Exception ex) { SetStatus("置顶操作失败：" + ex.Message); }
            });
            var pinPip = CreateRect(pinRect, "Pip", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 14f), new Vector2(10f, 10f));
            var pinPipImg = pinPip.gameObject.AddComponent<Image>();
            pinPipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            pinPipImg.color = Color.white;
            pinPipImg.raycastTarget = false;
            var pinTxt = CreateText(pinRect, "T", song.IsPinned ? "取消置顶" : "置顶", _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            AddShadow(pinTxt);
            SetAnchored(pinTxt.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, 0f, -10f, 80f, 26f);

            // Delete action button (right slot inside drawer — hidden until swiped right!)
            var delRect = CreateRect(drawerRect, "BtnDeleteSong",
                new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                new Vector2(-6f, 0f), new Vector2(84f, 78f));
            var delImg = delRect.gameObject.AddComponent<Image>();
            delImg.sprite = HexagonUiFactory.GetMiniChipActiveSprite();
            delImg.type = Image.Type.Sliced;
            delImg.color = new Color(1.00f, 0.36f, 0.46f, 0.98f);
            delRect.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                try
                {
                    _repository.DeleteSong(songId);
                    SetStatus($"已删除歌曲「{song.DisplayTitle}」（可点击右上角「撤销」一键恢复）");
                    RefreshCurrentTab();
                }
                catch (Exception ex) { SetStatus("删除失败：" + ex.Message); }
            });
            var delPip = CreateRect(delRect, "Pip", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 14f), new Vector2(10f, 10f));
            var delPipImg = delPip.gameObject.AddComponent<Image>();
            delPipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            delPipImg.color = new Color(1f, 0.85f, 0.88f, 1f);
            delPipImg.raycastTarget = false;
            var delTxt = CreateText(delRect, "T", "删除", _cjkFont, 15, TextAnchor.MiddleCenter, Color.white);
            AddShadow(delTxt);
            SetAnchored(delTxt.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, 0f, -10f, 80f, 26f);

            // 2. Foreground Sliding Crystal Song Strip
            var cardRect = CreateRect(containerGo.transform, "SongCardForeground",
                Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var rowBg = cardRect.gameObject.AddComponent<Image>();
            rowBg.sprite = HexagonUiFactory.GetGlassPanelSprite();
            rowBg.type = Image.Type.Sliced;
            rowBg.color = song.IsPinned
                ? new Color(1.00f, 0.97f, 0.92f, 0.94f)
                : new Color(0.95f, 0.93f, 1.00f, 0.92f);
            rowBg.raycastTarget = true;

            var swiper = cardRect.gameObject.AddComponent<SwipeableSongRow>();
            swiper.Configure(cardRect, drawerWidth);

            // Subtle left swipe-affordance grip + side-theme accent bar
            var side = ChartVisualSideExtensions.Resolve(song.Side, song.Bg);
            Color sideColor = side switch
            {
                ChartVisualSide.Conflict => new Color(0.78f, 0.36f, 0.90f, 0.96f),
                ChartVisualSide.Colorless => new Color(0.90f, 0.94f, 1.00f, 0.96f),
                ChartVisualSide.Lephon => new Color(0.90f, 0.30f, 0.44f, 0.96f),
                _ => new Color(0.38f, 0.82f, 0.96f, 0.96f)
            };
            var sideBar = CreateRect(cardRect, "SideAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(0f, 0.5f), new Vector2(5f, 0f), new Vector2(4f, -24f));
            var sideBarImg = sideBar.gameObject.AddComponent<Image>();
            sideBarImg.color = song.IsPinned ? new Color(0.98f, 0.82f, 0.42f, 1f) : sideColor;
            sideBarImg.raycastTarget = false;

            // Framed Jacket with crisp border
            string jacketPath = Path.Combine(songDir, "1080_base.jpg");
            if (!File.Exists(jacketPath)) jacketPath = Path.Combine(songDir, "base.jpg");

            var jFrame = CreateRect(cardRect, "JacketFrame", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(18f, 0f), new Vector2(82f, 82f));
            var jFrameImg = jFrame.gameObject.AddComponent<Image>();
            jFrameImg.color = new Color(0.90f, 0.88f, 1f, 0.55f);
            jFrameImg.raycastTarget = false;
            var jRect = CreateRect(jFrame, "Jacket", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-3f, -3f));
            var jImg = jRect.gameObject.AddComponent<RawImage>();
            jImg.texture = _gameplay.TextureLoader.LoadTexture(jacketPath, TextureWrapMode.Clamp, false) ?? _gameplay.TextureLoader.WhiteFallback;
            jImg.raycastTarget = false;

            // Song Title + optional Pinned golden diamond badge
            float titleLeft = 114f;
            if (song.IsPinned)
            {
                var pinBadge = CreateRect(cardRect, "PinnedBadge", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(114f, -18f), new Vector2(54f, 22f));
                var pbImg = pinBadge.gameObject.AddComponent<Image>();
                pbImg.sprite = HexagonUiFactory.GetMiniChipSprite();
                pbImg.type = Image.Type.Sliced;
                pbImg.color = new Color(0.94f, 0.72f, 0.26f, 0.96f);
                pbImg.raycastTarget = false;
                var pbTxt = CreateText(pinBadge, "T", "置顶", _cjkFont, 11, TextAnchor.MiddleCenter, Color.white);
                AddShadow(pbTxt);
                StretchFull(pbTxt.rectTransform);
                titleLeft = 174f;
            }

            var titleTxt = CreateText(cardRect, "Title", song.DisplayTitle, SelectFontForLabel(_titleFont, song.DisplayTitle, _cjkFont), 21, TextAnchor.MiddleLeft, Color.white);
            AddShadow(titleTxt);
            SetAnchored(titleTxt.rectTransform, 0f, 1f, 0f, 1f, titleLeft, -14f, 440f, 32f);

            string sideTag = side switch { ChartVisualSide.Conflict => "Conflict", ChartVisualSide.Colorless => "Colorless", ChartVisualSide.Lephon => "Lephon", _ => "Light" };
            var artistTxt = CreateText(cardRect, "Artist", $"{song.Artist}", _cjkFont, 14, TextAnchor.MiddleLeft, new Color(0.86f, 0.88f, 0.98f, 0.94f));
            AddShadow(artistTxt);
            SetAnchored(artistTxt.rectTransform, 0f, 1f, 0f, 1f, 114f, -48f, 440f, 24f);

            var metaTxt = CreateText(cardRect, "Meta", $"BPM {song.Bpm}   ·   {sideTag}   ·   右滑操作", _cjkFont, 12, TextAnchor.MiddleLeft, new Color(0.74f, 0.78f, 0.92f, 0.82f));
            SetAnchored(metaTxt.rectTransform, 0f, 1f, 0f, 1f, 114f, -73f, 360f, 20f);

            // Right-Side Authentic Arcaea Faceted Diamond Difficulty Badges (matching Image #14 top-left!)
            if (song.Difficulties != null && song.Difficulties.Count > 0)
            {
                var playableDiffs = new List<DifficultyEntry>(song.Difficulties.Count);
                for (int d = 0; d < song.Difficulties.Count; d++)
                {
                    var diff = song.Difficulties[d];
                    string aff = Path.Combine(songDir, $"{diff.RatingClass}.aff");
                    if (File.Exists(aff)) playableDiffs.Add(diff);
                }
                playableDiffs.Sort((a, b) => a.RatingClass.CompareTo(b.RatingClass));

                var diffHost = CreateRect(cardRect, "DifficultyDiamonds",
                    new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
                    new Vector2(-18f, 0f), new Vector2(Mathf.Max(80f, playableDiffs.Count * 84f), 88f));
                var hlg = diffHost.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.spacing = 10f;
                hlg.childControlWidth = false;
                hlg.childControlHeight = false;
                hlg.childAlignment = TextAnchor.MiddleRight;

                var capturedSong = song;
                for (int d = 0; d < playableDiffs.Count; d++)
                {
                    var diff = playableDiffs[d];
                    int cls = diff.RatingClass;
                    BuildArcaeaDifficultyDiamondButton(diffHost, diff, () => LaunchSong(capturedSong, cls, songDir));
                }
            }
        }

        /// <summary>
        /// Authentic Arcaea rotated faceted diamond difficulty button matching Image #14 top-left:
        /// Cyan PAST / Emerald PRESENT / Magenta FUTURE / Crimson BEYOND / Indigo ETERNAL.
        /// </summary>
        private void BuildArcaeaDifficultyDiamondButton(Transform parent, DifficultyEntry diff, Action onClick)
        {
            int cls = diff.RatingClass;
            string fullName = cls switch
            {
                0 => "PAST",
                1 => "PRESENT",
                2 => "FUTURE",
                3 => "BEYOND",
                4 => "ETERNAL",
                _ => "FUTURE"
            };
            Color gemColor = cls switch
            {
                0 => new Color(0.24f, 0.66f, 0.80f, 1f), // Sky Cyan (PAST)
                1 => new Color(0.43f, 0.69f, 0.28f, 1f), // Emerald Green (PRESENT)
                2 => new Color(0.59f, 0.21f, 0.53f, 1f), // Magenta Plum (FUTURE)
                3 => new Color(0.68f, 0.14f, 0.24f, 1f), // Crimson Red (BEYOND)
                4 => new Color(0.39f, 0.31f, 0.69f, 1f), // Royal Indigo (ETERNAL)
                _ => new Color(0.59f, 0.21f, 0.53f, 1f)
            };
            Color labelAccent = cls switch
            {
                0 => new Color(0.68f, 0.94f, 1.00f, 1f),
                1 => new Color(0.78f, 0.98f, 0.68f, 1f),
                2 => new Color(0.98f, 0.74f, 0.96f, 1f),
                3 => new Color(1.00f, 0.70f, 0.76f, 1f),
                4 => new Color(0.82f, 0.78f, 1.00f, 1f),
                _ => Color.white
            };
            string ratingStr = diff.Rating + (diff.RatingPlus ? "+" : "");

            var cellRect = CreateRect(parent, $"DiffDiamond_{cls}",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(74f, 84f));

            // Click target covers the full diamond cell
            var hitImg = cellRect.gameObject.AddComponent<Image>();
            hitImg.color = new Color(0f, 0f, 0f, 0f);
            var btn = cellRect.gameObject.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            // Subtle outer double-diamond highlight ring for Future / Beyond / Eternal
            if (cls >= 2)
            {
                var haloRect = CreateRect(cellRect, "Halo",
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(0f, 4f), new Vector2(72f, 72f));
                var haloImg = haloRect.gameObject.AddComponent<Image>();
                haloImg.sprite = HexagonUiFactory.GetDifficultyDiamondSprite();
                haloImg.color = new Color(labelAccent.r, labelAccent.g, labelAccent.b, 0.36f);
                haloImg.raycastTarget = false;
            }

            // Faceted 45° rotated crystal diamond gem
            var gemRect = CreateRect(cellRect, "Gem",
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0f, 4f), new Vector2(64f, 64f));
            var gemImg = gemRect.gameObject.AddComponent<Image>();
            gemImg.sprite = HexagonUiFactory.GetSongSelectDiamondSprite();
            gemImg.color = gemColor;
            gemImg.raycastTarget = false;

            btn.targetGraphic = gemImg;
            var colors = btn.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.82f, 0.82f, 0.88f, 1f);
            btn.colors = colors;

            // Bold numeric difficulty rating centered inside diamond (e.g. 7+, 9, 10+, 12)
            int numFontSize = ratingStr.Length >= 3 ? 21 : 24;
            var numTxt = CreateText(gemRect, "Rating", ratingStr, _numFont, numFontSize, TextAnchor.MiddleCenter, Color.white);
            AddShadow(numTxt);
            SetAnchored(numTxt.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, 0f, 2f, 62f, 32f);

            // Crisp frosted bottom label ribbon (PAST / PRESENT / FUTURE / BEYOND / ETERNAL) like Image #14
            var lblBack = CreateRect(cellRect, "LabelBack",
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 2f), new Vector2(66f, 16f));
            var lblBackImg = lblBack.gameObject.AddComponent<Image>();
            lblBackImg.color = new Color(0.11f, 0.08f, 0.20f, 0.76f);
            lblBackImg.raycastTarget = false;

            var clsTxt = CreateText(lblBack, "Class", fullName, _numFont, 10, TextAnchor.MiddleCenter, labelAccent);
            AddShadow(clsTxt);
            StretchFull(clsTxt.rectTransform);
        }

        private void LaunchSong(SongEntry song, int ratingClass, string songDir)
        {
            _rootGo.SetActive(false);
            _gameplay.LoadChartFromSongEntry(song, ratingClass, songDir, useOpeningShutter: true);
        }

        // MARK: - Tab 2: 403x717 Vertical Pack Cover & Category Manager

        private void RenderPackManagerTab()
        {
            // Left Sidebar: Categories & Create Actions
            CreateCrystalScrollList(_contentHost, "CategorySidebar", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(238f, 0f), out var sideContent);

            AddSidebarSectionLabel(sideContent, "MANAGE  新建管理");
            AddSidebarActionChip(sideContent, "＋ 新建分类", () =>
            {
                ShowTextPrompt("新建曲包分类名称", "", name =>
                {
                    try
                    {
                        string id = "cat_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        _repository.CreateCategory(id, name);
                        _selectedCategoryId = id;
                        SetStatus($"已新建分类「{name}」");
                        RefreshCurrentTab();
                    }
                    catch (Exception ex) { SetStatus("新建分类失败：" + ex.Message); }
                });
            });

            AddSidebarActionChip(sideContent, "＋ 新建曲包 (403×717)", () =>
            {
                ShowTextPrompt("新建曲包名称", "", name =>
                {
                    try
                    {
                        string id = "pack_" + Guid.NewGuid().ToString("N").Substring(0, 8);
                        string cat = _selectedCategoryId == "all" ? "default" : _selectedCategoryId;
                        var entry = new PackEntry(id, new Dictionary<string, string> { ["en"] = name, ["zh-Hans"] = name }, category: cat);
                        _coverManager.EnsureDefaultCover(id, name);
                        _repository.CreatePack(entry);
                        SetStatus($"已新建曲包「{name}」并生成 403×717 竖版默认封面");
                        RefreshCurrentTab();
                    }
                    catch (Exception ex) { SetStatus("新建曲包失败：" + ex.Message); }
                });
            });

            AddSidebarSectionLabel(sideContent, "CATEGORIES  分类筛选");
            AddSidebarRow(sideContent, "全部分类", _repository.Packlist.Packs.Count.ToString(), _selectedCategoryId == "all", () => { _selectedCategoryId = "all"; RefreshCurrentTab(); });
            for (int i = 0; i < _repository.Packlist.Categories.Count; i++)
            {
                var cat = _repository.Packlist.Categories[i];
                string cid = cat.Id;
                int pCount = 0;
                for (int p = 0; p < _repository.Packlist.Packs.Count; p++)
                    if (string.Equals(_repository.Packlist.Packs[p].Category, cid, StringComparison.OrdinalIgnoreCase)) pCount++;
                AddSidebarRow(sideContent, cat.Title, pCount.ToString(), _selectedCategoryId == cid, () => { _selectedCategoryId = cid; RefreshCurrentTab(); });
            }

            // Right Area: 403x717 Vertical Pack Cover Crystal Showcase Grid
            CreateCrystalScrollGrid(_contentHost, "PackCoverGrid", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(250f, 0f), Vector2.zero, new Vector2(188f, 368f), out var gridContent);

            for (int i = 0; i < _repository.Packlist.Packs.Count; i++)
            {
                var pack = _repository.Packlist.Packs[i];
                if (_selectedCategoryId != "all" && !string.Equals(pack.Category, _selectedCategoryId, StringComparison.OrdinalIgnoreCase))
                    continue;
                BuildVerticalPackCard(gridContent, pack);
            }
        }

        private void BuildVerticalPackCard(Transform parent, PackEntry pack)
        {
            var cardGo = new GameObject("PackCard_" + pack.Id);
            cardGo.transform.SetParent(parent, false);
            var cardBg = cardGo.AddComponent<Image>();
            cardBg.sprite = HexagonUiFactory.GetGlassPanelSprite();
            cardBg.type = Image.Type.Sliced;

            // Exact 403:717 vertical aspect cover (160 x 284) inside framed crystal border; click cover to view pack songs!
            var covFrame = CreateRect(cardGo.transform, "CoverFrame", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(164f, 288f));
            covFrame.gameObject.AddComponent<Image>().color = new Color(0.88f, 0.85f, 1f, 0.36f);

            var covRect = CreateRect(covFrame, "Cover", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-3f, -3f));
            var covImg = covRect.gameObject.AddComponent<RawImage>();
            covImg.texture = LoadPackCoverTexture(pack);

            string pid = pack.Id;
            covRect.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                _selectedPackId = pid;
                SwitchTab(LibraryTab.SongSelect);
            });

            // Top-right song count pill overlaid cleanly on cover
            int songCount = CountSongsInPack(pid);
            var countPill = CreateRect(covRect, "SongCountPill", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-6f, -6f), new Vector2(54f, 22f));
            var cpImg = countPill.gameObject.AddComponent<Image>();
            cpImg.sprite = HexagonUiFactory.GetInputFieldSprite();
            cpImg.type = Image.Type.Sliced;
            var cpTxt = CreateText(countPill, "Val", $"{songCount} 曲", _cjkFont, 11, TextAnchor.MiddleCenter, new Color(0.84f, 0.94f, 1f, 1f));
            StretchFull(cpTxt.rectTransform);

            var title = CreateText(cardGo.transform, "Name", pack.DisplayName, SelectFontForLabel(_titleFont, pack.DisplayName, _cjkFont), 15, TextAnchor.MiddleCenter, Color.white);
            AddShadow(title);
            SetAnchored(title.rectTransform, 0.5f, 0f, 0.5f, 0f, 0f, 42f, 172f, 24f);

            // Replace Cover (EXIF + Aspect-Fill 403x717) crystal chip
            bool isDefaultBase = string.Equals(pid, "base", StringComparison.OrdinalIgnoreCase);
            var repRect = CreateRect(cardGo.transform, "ReplaceCover",
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(10f, 10f), new Vector2(isDefaultBase ? 168f : 104f, 28f));
            var repImg = repRect.gameObject.AddComponent<Image>();
            repImg.sprite = HexagonUiFactory.GetMiniChipSprite();
            repImg.type = Image.Type.Sliced;
            repRect.gameObject.AddComponent<Button>().onClick.AddListener(() => OnReplacePackCover(pid));
            var repTxt = CreateText(repRect, "T", "更换封面", _cjkFont, 12, TextAnchor.MiddleCenter, Color.white);
            AddShadow(repTxt);
            StretchFull(repTxt.rectTransform);

            // Delete Pack crystal chip (hidden for default "base" pack)
            if (!isDefaultBase)
            {
                var delRect = CreateRect(cardGo.transform, "DelPack",
                    new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                    new Vector2(-10f, 10f), new Vector2(58f, 28f));
                var delImg = delRect.gameObject.AddComponent<Image>();
                delImg.sprite = HexagonUiFactory.GetMiniChipSprite();
                delImg.type = Image.Type.Sliced;
                delImg.color = new Color(0.86f, 0.36f, 0.44f, 0.92f);
                delRect.gameObject.AddComponent<Button>().onClick.AddListener(() =>
                {
                    try
                    {
                        _repository.DeletePack(pid);
                        SetStatus($"已删除曲包「{pack.DisplayName}」（可点击右上角「撤销」恢复）");
                        RefreshCurrentTab();
                    }
                    catch (Exception ex) { SetStatus("删除失败：" + ex.Message); }
                });
                var delTxt = CreateText(delRect, "T", "删除", _cjkFont, 12, TextAnchor.MiddleCenter, Color.white);
                AddShadow(delTxt);
                StretchFull(delTxt.rectTransform);
            }
        }

        private Texture2D LoadPackCoverTexture(PackEntry pack)
        {
            string path = _coverManager.ResolveCoverPath(pack);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return _gameplay.TextureLoader.WhiteFallback;

            string key = path + ":" + File.GetLastWriteTimeUtc(path).Ticks;
            if (_coverTextureCache.TryGetValue(key, out var cached) && cached != null)
                return cached;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (tex.LoadImage(File.ReadAllBytes(path)))
            {
                _coverTextureCache[key] = tex;
                return tex;
            }
            Destroy(tex);
            return _gameplay.TextureLoader.WhiteFallback;
        }

        private void OnReplacePackCover(string packId)
        {
            NativeDocumentPickerBridge.PickImageFile(path =>
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                try
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    string savedName = _coverManager.ImportCustomCover(packId, bytes);
                    var pack = _repository.Packlist.Packs.Find(p => string.Equals(p.Id, packId, StringComparison.OrdinalIgnoreCase));
                    if (pack != null)
                    {
                        var updated = pack.Clone();
                        updated.CustomCoverFileName = savedName;
                        _repository.UpdatePack(updated);
                    }
                    SetStatus("已通过 EXIF 校正并按 403×717 等比居中裁剪更新曲包封面！");
                    RefreshCurrentTab();
                }
                catch (Exception ex)
                {
                    SetStatus("更换封面失败：" + ex.Message);
                }
            });
        }

        // MARK: - Tab 3: Global Background & Track Theme Override

        private void RenderThemeOverridesTab()
        {
            var theme = _gameplay.ThemeOverrides;
            CreateCrystalScrollList(_contentHost, "ThemeScroll", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, out var content);

            // Top chamfered crystal status & action summary card
            var bar = new GameObject("ThemeSummary");
            bar.transform.SetParent(content, false);
            var barImg = bar.AddComponent<Image>();
            barImg.sprite = HexagonUiFactory.GetGlassPanelSprite();
            barImg.type = Image.Type.Sliced;
            var barLe = bar.AddComponent<LayoutElement>();
            barLe.preferredHeight = 82f;

            string bgStat = theme.State.IsGlobalBackgroundOverrideEnabled ? "全局自定义背景已启用" : "使用曲目原背景";
            string trStat = theme.State.IsGlobalTrackOverrideEnabled ? "全局自定义轨道已启用" : "使用曲目原轨道";
            var stTxt = CreateText(bar.transform, "Stat", $"当前主题：{bgStat}   ·   {trStat}", _cjkFont, 15, TextAnchor.MiddleLeft, Color.white);
            AddShadow(stTxt);
            SetAnchored(stTxt.rectTransform, 0f, 0.5f, 0f, 0.5f, 22f, 0f, 440f, 36f);

            var btnGroup = CreateRect(bar.transform, "ThemeBtns", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(680f, 42f));
            var hlg = btnGroup.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childAlignment = TextAnchor.MiddleRight;

            CreateToolbarChip(btnGroup, theme.State.EnableSixKeyReplacementCompatibility ? "6K 切片兼容：开" : "6K 切片兼容：关", 150f, theme.State.EnableSixKeyReplacementCompatibility, () =>
            {
                theme.SetSixKeyReplacementCompatibility(!theme.State.EnableSixKeyReplacementCompatibility);
                _gameplay.RefreshActiveThemeOverride();
                RefreshCurrentTab();
            });
            CreateToolbarChip(btnGroup, "自定义背景图", 124f, false, () =>
            {
                NativeDocumentPickerBridge.PickImageFile(p =>
                {
                    if (string.IsNullOrEmpty(p) || !File.Exists(p)) return;
                    theme.ReplaceGlobalBackground(File.ReadAllBytes(p));
                    _gameplay.RefreshActiveThemeOverride();
                    SetStatus("已替换全局游玩背景！");
                    RefreshCurrentTab();
                });
            });
            CreateToolbarChip(btnGroup, "自定义轨道图", 124f, false, () =>
            {
                NativeDocumentPickerBridge.PickImageFile(p =>
                {
                    if (string.IsNullOrEmpty(p) || !File.Exists(p)) return;
                    theme.ReplaceGlobalTrack(File.ReadAllBytes(p));
                    _gameplay.RefreshActiveThemeOverride();
                    SetStatus("已替换全局游玩轨道（6K 自动采样单轨切片展开）！");
                    RefreshCurrentTab();
                });
            });
            CreateToolbarChip(btnGroup, "一键恢复全部默认", 150f, false, () =>
            {
                theme.RestoreAllOverrides();
                _gameplay.RefreshActiveThemeOverride();
                SetStatus("已一键恢复全部原背景与原轨道！");
                RefreshCurrentTab();
            });

            // Quick preset bundled tracks
            AddSectionHeader(content, "内置轨道快速替换（点击即生效，兼容 4K & 6K 单轨切片）");
            string imgDir = Path.Combine(Application.streamingAssetsPath, "BundledSkinAssets", "img");
            if (Directory.Exists(imgDir))
            {
                var trackRow = CreateWrapContainer(content, "TracksRow");
                foreach (string file in Directory.GetFiles(imgDir, "track*.png"))
                {
                    string name = Path.GetFileNameWithoutExtension(file);
                    if (name.Contains("critical") || name.Contains("divider") || name.Contains("hit") || name.Contains("extra"))
                        continue;
                    string captured = file;
                    CreateWrapChip(trackRow, name, () =>
                    {
                        theme.ReplaceGlobalTrack(File.ReadAllBytes(captured));
                        _gameplay.RefreshActiveThemeOverride();
                        SetStatus($"已将全局轨道替换为 {name}");
                        RefreshCurrentTab();
                    });
                }
            }

            // Quick preset bundled backgrounds
            AddSectionHeader(content, "内置背景快速替换（精选常用，共 232 张本地背景可用）");
            string bgDir = Path.Combine(Application.streamingAssetsPath, "BundledSkinAssets", "img", "bg", "1080");
            if (Directory.Exists(bgDir))
            {
                var bgRow = CreateWrapContainer(content, "BgRow");
                int added = 0;
                foreach (string file in Directory.GetFiles(bgDir))
                {
                    string ext = Path.GetExtension(file);
                    if (!ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string stem = Path.GetFileNameWithoutExtension(file);
                    if (stem.EndsWith("_clear", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrEmpty(_bgFilter) && stem.IndexOf(_bgFilter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string captured = file;
                    CreateWrapChip(bgRow, stem, () =>
                    {
                        theme.ReplaceGlobalBackground(File.ReadAllBytes(captured));
                        _gameplay.RefreshActiveThemeOverride();
                        SetStatus($"已将全局背景替换为 {stem}");
                        RefreshCurrentTab();
                    });
                    if (++added >= 48) break;
                }
            }
        }

        // MARK: - Top Bar Import / Undo / Inbox Actions

        private void OnImportZipClicked()
        {
            if (_isBusy) return;
            NativeDocumentPickerBridge.PickZipFile(path =>
            {
                if (string.IsNullOrEmpty(path)) return;
                RunAsyncImport(path, "ZIP 谱面包");
            });
        }

        private void OnImportFolderClicked()
        {
            if (_isBusy) return;
            NativeDocumentPickerBridge.PickFolder(path =>
            {
                if (string.IsNullOrEmpty(path)) return;
                RunAsyncImport(path, "整包文件夹");
            });
        }

        private async void RunAsyncImport(string path, string label)
        {
            _isBusy = true;
            SetStatus($"正在后台导入 {label}：{Path.GetFileName(path)}...");
            try
            {
                var report = await Task.Run(() => _importer.ImportExternalPath(path));
                SetStatus($"导入成功：曲包「{report.PackDisplayName}」共 {report.ImportedSongs.Count} 首曲目 / {report.TotalAffCount} 份谱面（支持一键撤销）");
                _selectedPackId = report.PackId;
                RefreshCurrentTab();
            }
            catch (Exception ex)
            {
                SetStatus($"导入失败：{ex.Message}");
            }
            finally
            {
                _isBusy = false;
            }
        }

        private async void OnScanInboxClicked()
        {
            if (_isBusy) return;
            _isBusy = true;
            SetStatus("正在扫描共享目录 Inbox/ ...");
            try
            {
                var reports = await Task.Run(() => _importer.ScanSharedInbox(new[] { SandboxBootstrap.InboxPath }));
                int songs = 0;
                for (int i = 0; i < reports.Count; i++) songs += reports[i].ImportedSongs.Count;
                SetStatus(songs > 0
                    ? $"Inbox 扫描完成：成功导入 {reports.Count} 个项目，共 {songs} 首曲目！"
                    : $"Inbox 目录为空（{SandboxBootstrap.InboxPath}），请先将 .zip 或曲包文件夹放入 Inbox/");
                RefreshCurrentTab();
            }
            catch (Exception ex)
            {
                SetStatus($"扫描 Inbox 失败：{ex.Message}");
            }
            finally
            {
                _isBusy = false;
            }
        }

        private void OnUndoClicked()
        {
            if (!_repository.CanUndoLastChange) return;
            try
            {
                string desc = _repository.LastUndoDescription;
                _repository.UndoLastChange();
                SetStatus($"已撤销最近一次修改：{desc}");
                RefreshCurrentTab();
            }
            catch (Exception ex)
            {
                SetStatus("撤销失败：" + ex.Message);
            }
        }

        private void OnCopySandboxPath()
        {
            string p = SandboxBootstrap.RootPath;
            NativeDocumentPickerBridge.CopyToClipboard(p);
            SetStatus($"已复制沙盒路径（可在 Filza 中直达）：{p}");
        }

        private void SetStatus(string msg)
        {
            if (_statusBannerText != null) _statusBannerText.text = msg;
        }

        // MARK: - Crystal UI Helpers

        private void CreateNavTabButton(Transform parent, string label, float width, out Image img, out Image pip, Action onClick)
        {
            var r = CreateRect(parent, "Tab_" + label, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(width, 40f));
            img = r.gameObject.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetMiniChipSprite();
            img.type = Image.Type.Sliced;
            r.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());

            var pRect = CreateRect(r, "Pip", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(15f, 0f), new Vector2(8f, 8f));
            pip = pRect.gameObject.AddComponent<Image>();
            pip.sprite = HexagonUiFactory.GetDiamondPipSprite();
            pip.raycastTarget = false;

            var t = CreateText(r, "Label", label, _cjkFont, 15, TextAnchor.MiddleCenter, Color.white);
            AddShadow(t);
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = new Vector2(12f, 0f);
            t.rectTransform.offsetMax = new Vector2(-4f, 0f);
        }

        private Image CreateToolbarChip(Transform parent, string label, float width, bool primaryHighlight, Action onClick)
        {
            var r = CreateRect(parent, "TopBtn_" + label, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(width, 38f));
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = primaryHighlight ? HexagonUiFactory.GetMiniChipActiveSprite() : HexagonUiFactory.GetMiniChipSprite();
            img.type = Image.Type.Sliced;
            r.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var t = CreateText(r, "Label", label, _cjkFont, 13, TextAnchor.MiddleCenter, Color.white);
            AddShadow(t);
            StretchFull(t.rectTransform);
            return img;
        }

        private void CreateHexActionButton(Transform parent, string label, Vector2 centerPos, Vector2 size, bool primary, Action onClick)
        {
            var r = CreateRect(parent, "Btn_" + label, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), centerPos, size);
            var img = r.gameObject.AddComponent<Image>();
            img.sprite = primary ? HexagonUiFactory.GetPrimaryHexSprite() : HexagonUiFactory.GetSecondaryHexSprite();
            img.type = Image.Type.Simple;
            r.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var t = CreateText(r, "T", label, _cjkFont, 16, TextAnchor.MiddleCenter, Color.white);
            AddShadow(t);
            StretchFull(t.rectTransform);
        }

        private void AddSidebarSectionLabel(Transform parent, string text)
        {
            var go = new GameObject("Sec_" + text);
            go.transform.SetParent(parent, false);
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 24f;
            var t = CreateText(go.transform, "T", text, _numFont, 11, TextAnchor.MiddleLeft, new Color(0.72f, 0.78f, 0.96f, 0.78f));
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = new Vector2(8f, 0f);
            t.rectTransform.offsetMax = Vector2.zero;
        }

        private void AddSidebarActionChip(Transform parent, string label, Action onClick)
        {
            var go = new GameObject("SideAct_" + label);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetMiniChipSprite();
            img.type = Image.Type.Sliced;
            img.color = new Color(0.78f, 0.92f, 1f, 0.95f);
            go.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 38f;
            var txt = CreateText(go.transform, "T", label, _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            AddShadow(txt);
            StretchFull(txt.rectTransform);
        }

        private void AddSidebarRow(Transform parent, string label, string countStr, bool selected, Action onClick)
        {
            var go = new GameObject("Side_" + label);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = selected ? HexagonUiFactory.GetMiniChipActiveSprite() : HexagonUiFactory.GetMiniChipSprite();
            img.type = Image.Type.Sliced;
            img.color = selected ? Color.white : new Color(0.86f, 0.84f, 0.96f, 0.76f);
            go.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 42f;

            var pip = CreateRect(go.transform, "Pip", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(15f, 0f), new Vector2(8f, 8f));
            var pipImg = pip.gameObject.AddComponent<Image>();
            pipImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            pipImg.color = selected ? new Color(0.68f, 0.96f, 1f, 1f) : new Color(0.70f, 0.66f, 0.86f, 0.36f);
            pipImg.raycastTarget = false;

            var txt = CreateText(go.transform, "T", label, _cjkFont, 14, TextAnchor.MiddleLeft, Color.white);
            AddShadow(txt);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = new Vector2(0.78f, 1f);
            txt.rectTransform.offsetMin = new Vector2(28f, 0f);
            txt.rectTransform.offsetMax = Vector2.zero;

            var cnt = CreateText(go.transform, "Cnt", countStr, _numFont, 13, TextAnchor.MiddleRight, selected ? new Color(0.78f, 0.96f, 1f, 1f) : new Color(0.78f, 0.78f, 0.92f, 0.82f));
            cnt.rectTransform.anchorMin = new Vector2(0.72f, 0f);
            cnt.rectTransform.anchorMax = Vector2.one;
            cnt.rectTransform.offsetMin = Vector2.zero;
            cnt.rectTransform.offsetMax = new Vector2(-12f, 0f);
        }

        private void AddSectionHeader(Transform parent, string text)
        {
            var go = new GameObject("Header");
            go.transform.SetParent(parent, false);
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 34f;
            var pip = CreateRect(go.transform, "Pip", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(8f, 0f), new Vector2(9f, 9f));
            var pImg = pip.gameObject.AddComponent<Image>();
            pImg.sprite = HexagonUiFactory.GetDiamondPipSprite();
            pImg.color = new Color(0.72f, 0.90f, 1f, 0.95f);

            var t = CreateText(go.transform, "T", text, _cjkFont, 15, TextAnchor.MiddleLeft, new Color(0.92f, 0.90f, 1f, 1f));
            AddShadow(t);
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = new Vector2(22f, 0f);
            t.rectTransform.offsetMax = Vector2.zero;
        }

        private Transform CreateWrapContainer(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var grid = go.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(166f, 36f);
            grid.spacing = new Vector2(8f, 8f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 7;
            var csf = go.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return go.transform;
        }

        private void CreateWrapChip(Transform parent, string label, Action onClick)
        {
            var go = new GameObject("Chip_" + label);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = HexagonUiFactory.GetMiniChipSprite();
            img.type = Image.Type.Sliced;
            go.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var t = CreateText(go.transform, "T", label, _numFont, 13, TextAnchor.MiddleCenter, Color.white);
            AddShadow(t);
            StretchFull(t.rectTransform);
        }

        private static GameObject CreateCrystalScrollList(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, out Transform content)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            var bg = go.AddComponent<Image>();
            bg.sprite = HexagonUiFactory.GetGlassPanelSprite();
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.85f, 0.82f, 0.96f, 0.68f);

            var vp = CreateRect(go.transform, "Viewport", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-8f, -8f));
            vp.gameObject.AddComponent<RectMask2D>();
            var sr = go.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 36f;

            var cGo = new GameObject("Content");
            cGo.transform.SetParent(vp, false);
            var cRect = cGo.AddComponent<RectTransform>();
            cRect.anchorMin = new Vector2(0f, 1f);
            cRect.anchorMax = new Vector2(1f, 1f);
            cRect.pivot = new Vector2(0.5f, 1f);
            cRect.anchoredPosition = Vector2.zero;
            cRect.sizeDelta = Vector2.zero;

            var vlg = cGo.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(10, 10, 10, 10);
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = cGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.viewport = vp;
            sr.content = cRect;
            content = cGo.transform;
            return go;
        }

        private static GameObject CreateCrystalScrollGrid(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Vector2 cellSize, out Transform content)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            var bg = go.AddComponent<Image>();
            bg.sprite = HexagonUiFactory.GetGlassPanelSprite();
            bg.type = Image.Type.Sliced;
            bg.color = new Color(0.85f, 0.82f, 0.96f, 0.68f);

            var vp = CreateRect(go.transform, "Viewport", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(-8f, -8f));
            vp.gameObject.AddComponent<RectMask2D>();
            var sr = go.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 36f;

            var cGo = new GameObject("Content");
            cGo.transform.SetParent(vp, false);
            var cRect = cGo.AddComponent<RectTransform>();
            cRect.anchorMin = new Vector2(0f, 1f);
            cRect.anchorMax = new Vector2(1f, 1f);
            cRect.pivot = new Vector2(0.5f, 1f);
            cRect.anchoredPosition = Vector2.zero;
            cRect.sizeDelta = Vector2.zero;

            var grid = cGo.AddComponent<GridLayoutGroup>();
            grid.padding = new RectOffset(16, 16, 16, 16);
            grid.spacing = new Vector2(16f, 16f);
            grid.cellSize = cellSize;

            var csf = cGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.viewport = vp;
            sr.content = cRect;
            content = cGo.transform;
            return go;
        }

        private static Font SelectFontForLabel(Font primary, string text, Font fallback)
        {
            if (primary == null) return fallback;
            if (string.IsNullOrEmpty(text)) return primary;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch > 0x007F && !primary.HasCharacter(ch))
                    return fallback ?? primary;
            }
            return primary;
        }

        private static void AddShadow(Text text)
        {
            var s = text.gameObject.AddComponent<Shadow>();
            s.effectColor = new Color(0.04f, 0.03f, 0.10f, 0.72f);
            s.effectDistance = new Vector2(1.2f, -1.2f);
        }

        private static RectTransform CreateRect(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var r = go.AddComponent<RectTransform>();
            r.anchorMin = aMin;
            r.anchorMax = aMax;
            r.pivot = pivot;
            r.anchoredPosition = pos;
            r.sizeDelta = size;
            return r;
        }

        private static void SetAnchored(RectTransform r, float ax, float ay, float px, float py, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(ax, ay);
            r.pivot = new Vector2(px, py);
            r.anchoredPosition = new Vector2(x, y);
            r.sizeDelta = new Vector2(w, h);
        }

        private static Text CreateText(Transform parent, string name, string content, Font font, int size, TextAnchor align, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.text = content;
            t.font = font;
            t.fontSize = size;
            t.alignment = align;
            t.color = color;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private static void StretchFull(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = Vector2.zero;
            r.offsetMax = Vector2.zero;
        }

        private void OnDestroy()
        {
            foreach (var tex in _coverTextureCache.Values)
                if (tex != null) Destroy(tex);
            _coverTextureCache.Clear();
        }
    }
}
