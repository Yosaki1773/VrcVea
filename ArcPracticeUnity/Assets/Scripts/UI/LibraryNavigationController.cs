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
    /// and Sandbox path copy for iPadOS Files / Filza.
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
        private Font _cjkFont;
        private Font _titleFont;

        private LibraryTab _activeTab = LibraryTab.SongSelect;
        private string _selectedCategoryId = "all";
        private string _selectedPackId = "all";
        private string _bgFilter = "";
        private bool _isBusy;

        private Text _statusBannerText;
        private Button _undoButton;
        private Text _undoButtonText;
        private Image _tabSongImg;
        private Image _tabPackImg;
        private Image _tabThemeImg;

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
            BuildUi(_gameplay.Hud.HudCanvas.transform);
            _rootGo.SetActive(false);
        }

        public void OpenLibrary()
        {
            if (_rootGo == null) return;
            _gameplay.EnterLibraryIdleMode();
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
                    if (!string.IsNullOrEmpty(refDoc.Songs[i].Id))
                        byId[refDoc.Songs[i].Id] = refDoc.Songs[i];

                bool changed = false;
                for (int i = 0; i < _repository.Songlist.Songs.Count; i++)
                {
                    var s = _repository.Songlist.Songs[i];
                    if (s == null || !string.Equals(s.Artist, "Unknown Artist", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!byId.TryGetValue(s.Id, out var meta)) continue;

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

        private void BuildUi(Transform canvasRoot)
        {
            var rootRect = CreateRect(canvasRoot, "LibraryNavigationRoot", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _rootGo = rootRect.gameObject;
            var bg = _rootGo.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.07f, 0.14f, 0.97f);
            bg.raycastTarget = true;

            // Top Header Bar
            var header = CreateRect(rootRect, "TopHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 64f));
            header.gameObject.AddComponent<Image>().color = new Color(0.13f, 0.10f, 0.22f, 0.98f);

            var brand = CreateText(header, "Brand", "ARC PRACTICE  曲库中心", _titleFont, 24, TextAnchor.MiddleLeft, Color.white);
            SetAnchored(brand.rectTransform, 0f, 0.5f, 0f, 0.5f, 24f, 0f, 290f, 44f);

            // Navigation Tabs
            _tabSongImg = CreateToolbarButton(header, "选曲游玩", new Vector2(320f, 0f), new Vector2(118f, 40f), () => SwitchTab(LibraryTab.SongSelect));
            _tabPackImg = CreateToolbarButton(header, "曲包封面", new Vector2(446f, 0f), new Vector2(118f, 40f), () => SwitchTab(LibraryTab.PackManager));
            _tabThemeImg = CreateToolbarButton(header, "主题替换", new Vector2(572f, 0f), new Vector2(118f, 40f), () => SwitchTab(LibraryTab.ThemeOverrides));

            // Right Action Buttons (strictly separated ZIP vs Folder pickers + Inbox + Undo + Copy Sandbox Path)
            CreateToolbarButton(header, "导入 ZIP", new Vector2(716f, 0f), new Vector2(88f, 38f), OnImportZipClicked);
            CreateToolbarButton(header, "导入文件夹", new Vector2(810f, 0f), new Vector2(102f, 38f), OnImportFolderClicked);
            CreateToolbarButton(header, "扫描 Inbox", new Vector2(918f, 0f), new Vector2(98f, 38f), OnScanInboxClicked);

            var undoRect = CreateRect(header, "UndoBtn", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(1022f, 0f), new Vector2(82f, 38f));
            undoRect.gameObject.AddComponent<Image>().color = new Color(0.28f, 0.22f, 0.42f, 0.95f);
            _undoButton = undoRect.gameObject.AddComponent<Button>();
            _undoButton.onClick.AddListener(OnUndoClicked);
            _undoButtonText = CreateText(undoRect, "Label", "撤销", _cjkFont, 15, TextAnchor.MiddleCenter, Color.white);
            StretchFull(_undoButtonText.rectTransform);

            CreateToolbarButton(header, "复制路径", new Vector2(1110f, 0f), new Vector2(82f, 38f), OnCopySandboxPath);
            CreateToolbarButton(header, "返回游玩", new Vector2(1198f, 0f), new Vector2(72f, 38f), CloseLibraryAndResumeGameplay);

            // Status / Feedback Strip
            var statusBar = CreateRect(rootRect, "StatusStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -64f), new Vector2(0f, 30f));
            statusBar.gameObject.AddComponent<Image>().color = new Color(0.10f, 0.08f, 0.18f, 0.95f);
            _statusBannerText = CreateText(statusBar, "StatusText", "就绪 · 可导入 ZIP / 文件夹、管理 403×717 竖版曲包封面或全局替换背景与轨道", _cjkFont, 13, TextAnchor.MiddleLeft, new Color(0.84f, 0.88f, 0.98f, 0.92f));
            SetAnchored(_statusBannerText.rectTransform, 0f, 0.5f, 0f, 0.5f, 24f, 0f, 1220f, 26f);

            // Dynamic Content Area
            _contentHost = CreateRect(rootRect, "ContentHost", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _contentHost.offsetMin = new Vector2(16f, 14f);
            _contentHost.offsetMax = new Vector2(-16f, -102f);

            BuildTextInputModal(rootRect);
        }

        private void BuildTextInputModal(Transform parent)
        {
            var modal = CreateRect(parent, "InputModal", Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            _modalRoot = modal.gameObject;
            modal.gameObject.AddComponent<Image>().color = new Color(0.03f, 0.02f, 0.06f, 0.72f);

            var box = CreateRect(modal, "Box", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(460f, 200f));
            box.gameObject.AddComponent<Image>().color = new Color(0.15f, 0.12f, 0.26f, 0.98f);
            box.gameObject.AddComponent<Outline>().effectColor = new Color(0.82f, 0.74f, 0.98f, 0.75f);

            _modalTitleText = CreateText(box, "Title", "新建名称", _cjkFont, 20, TextAnchor.MiddleCenter, Color.white);
            SetAnchored(_modalTitleText.rectTransform, 0.5f, 1f, 0.5f, 1f, 0f, -18f, 420f, 32f);

            var inRect = CreateRect(box, "Input", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 6f), new Vector2(380f, 42f));
            inRect.gameObject.AddComponent<Image>().color = new Color(0.08f, 0.06f, 0.14f, 1f);
            var inTxt = CreateText(inRect, "Text", "", _cjkFont, 17, TextAnchor.MiddleLeft, Color.white);
            inTxt.rectTransform.anchorMin = Vector2.zero;
            inTxt.rectTransform.anchorMax = Vector2.one;
            inTxt.rectTransform.offsetMin = new Vector2(10f, 0f);
            inTxt.rectTransform.offsetMax = new Vector2(-10f, 0f);
            _modalInput = inRect.gameObject.AddComponent<InputField>();
            _modalInput.textComponent = inTxt;

            CreateSimpleButton(box, "取消", new Vector2(130f, -158f), new Vector2(120f, 38f), () => _modalRoot.SetActive(false));
            CreateSimpleButton(box, "确定", new Vector2(280f, -158f), new Vector2(120f, 38f), () =>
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

            Color activeTabCol = new Color(0.42f, 0.32f, 0.64f, 1f);
            Color idleTabCol = new Color(0.22f, 0.18f, 0.34f, 0.92f);
            _tabSongImg.color = _activeTab == LibraryTab.SongSelect ? activeTabCol : idleTabCol;
            _tabPackImg.color = _activeTab == LibraryTab.PackManager ? activeTabCol : idleTabCol;
            _tabThemeImg.color = _activeTab == LibraryTab.ThemeOverrides ? activeTabCol : idleTabCol;

            _undoButton.interactable = _repository.CanUndoLastChange;
            _undoButtonText.color = _repository.CanUndoLastChange ? Color.white : new Color(0.6f, 0.6f, 0.7f, 0.6f);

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

        // MARK: - Tab 1: Song Select

        private void RenderSongSelectTab()
        {
            // Left Sidebar: Pack Filter
            var sidebar = CreateScrollList(_contentHost, "PackSidebar", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(236f, 0f), out var sideContent);
            sidebar.GetComponent<Image>().color = new Color(0.11f, 0.09f, 0.20f, 0.92f);

            AddSidebarRow(sideContent, $"全部歌曲 ({_repository.Songlist.Songs.Count})", _selectedPackId == "all", () => { _selectedPackId = "all"; RefreshCurrentTab(); });
            for (int i = 0; i < _repository.Packlist.Packs.Count; i++)
            {
                var p = _repository.Packlist.Packs[i];
                int count = 0;
                for (int s = 0; s < _repository.Songlist.Songs.Count; s++)
                    if (string.Equals(_repository.Songlist.Songs[s].Set, p.Id, StringComparison.OrdinalIgnoreCase)) count++;
                string pid = p.Id;
                AddSidebarRow(sideContent, $"{p.DisplayName} ({count})", _selectedPackId == pid, () => { _selectedPackId = pid; RefreshCurrentTab(); });
            }

            // Right Main Scrollable Song List
            var mainScroll = CreateScrollList(_contentHost, "SongListScroll", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(248f, 0f), Vector2.zero, out var songContent);
            mainScroll.GetComponent<Image>().color = new Color(0.10f, 0.08f, 0.17f, 0.80f);

            int shown = 0;
            for (int i = 0; i < _repository.Songlist.Songs.Count; i++)
            {
                var song = _repository.Songlist.Songs[i];
                if (_selectedPackId != "all" && !string.Equals(song.Set, _selectedPackId, StringComparison.OrdinalIgnoreCase))
                    continue;
                shown++;
                BuildSongCardRow(songContent, song);
            }

            if (shown == 0)
            {
                var empty = CreateText(songContent, "EmptyHint", "当前曲包暂无谱面 · 可点击顶部「导入 ZIP」「导入文件夹」或「扫描 Inbox」导入", _cjkFont, 17, TextAnchor.MiddleCenter, new Color(0.75f, 0.74f, 0.86f, 0.9f));
                var le = empty.gameObject.AddComponent<LayoutElement>();
                le.preferredHeight = 90f;
            }
        }

        private void BuildSongCardRow(Transform parent, SongEntry song)
        {
            var rowGo = new GameObject("Song_" + song.Id);
            rowGo.transform.SetParent(parent, false);
            var rowBg = rowGo.AddComponent<Image>();
            rowBg.color = new Color(0.16f, 0.13f, 0.27f, 0.92f);
            rowGo.AddComponent<Outline>().effectColor = new Color(0.72f, 0.65f, 0.90f, 0.35f);
            var le = rowGo.AddComponent<LayoutElement>();
            le.preferredHeight = 96f;
            le.flexibleWidth = 1f;

            string songDir = _repository.GetSongDirectory(song.Id);
            string jacketPath = Path.Combine(songDir, "1080_base.jpg");
            if (!File.Exists(jacketPath)) jacketPath = Path.Combine(songDir, "base.jpg");

            var jRect = CreateRect(rowGo.transform, "Jacket", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(12f, 0f), new Vector2(76f, 76f));
            var jImg = jRect.gameObject.AddComponent<RawImage>();
            jImg.texture = _gameplay.TextureLoader.LoadTexture(jacketPath, TextureWrapMode.Clamp, false) ?? _gameplay.TextureLoader.WhiteFallback;

            var titleTxt = CreateText(rowGo.transform, "Title", song.DisplayTitle, _titleFont, 20, TextAnchor.MiddleLeft, Color.white);
            SetAnchored(titleTxt.rectTransform, 0f, 1f, 0f, 1f, 102f, -12f, 440f, 28f);

            var artistTxt = CreateText(rowGo.transform, "Artist", $"{song.Artist}   ·   BPM {song.Bpm}   ·   ID: {song.Id}", _cjkFont, 13, TextAnchor.MiddleLeft, new Color(0.80f, 0.80f, 0.92f, 0.88f));
            SetAnchored(artistTxt.rectTransform, 0f, 1f, 0f, 1f, 102f, -42f, 480f, 22f);

            // Difficulty play pills (click any difficulty to launch straight into 3D gameplay!)
            float pillX = 102f;
            if (song.Difficulties != null)
            {
                for (int d = 0; d < song.Difficulties.Count; d++)
                {
                    var diff = song.Difficulties[d];
                    string aff = Path.Combine(songDir, $"{diff.RatingClass}.aff");
                    if (!File.Exists(aff)) continue;
                    int cls = diff.RatingClass;
                    string tag = cls switch { 0 => "PST", 1 => "PRS", 2 => "FTR", 3 => "BYD", 4 => "ETR", _ => "FTR" };
                    Color pillCol = cls switch
                    {
                        0 => new Color(0.16f, 0.54f, 0.68f, 0.95f),
                        1 => new Color(0.24f, 0.58f, 0.34f, 0.95f),
                        2 => new Color(0.46f, 0.24f, 0.58f, 0.95f),
                        3 => new Color(0.68f, 0.16f, 0.24f, 0.95f),
                        4 => new Color(0.32f, 0.26f, 0.64f, 0.95f),
                        _ => new Color(0.46f, 0.24f, 0.58f, 0.95f)
                    };
                    string plus = diff.RatingPlus == true ? "+" : "";
                    var pRect = CreateRect(rowGo.transform, $"Diff_{cls}", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(pillX, 8f), new Vector2(96f, 28f));
                    pRect.gameObject.AddComponent<Image>().color = pillCol;
                    var pBtn = pRect.gameObject.AddComponent<Button>();
                    var capturedSong = song;
                    pBtn.onClick.AddListener(() => LaunchSong(capturedSong, cls, songDir));
                    var pTxt = CreateText(pRect, "Txt", $"▶ {tag} {diff.Rating}{plus}", _cjkFont, 13, TextAnchor.MiddleCenter, Color.white);
                    StretchFull(pTxt.rectTransform);
                    pillX += 104f;
                }
            }

            // Right-side Move Pack & Delete Song buttons
            string songId = song.Id;
            var delRect = CreateRect(rowGo.transform, "DelSong", new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-14f, 0f), new Vector2(66f, 34f));
            delRect.gameObject.AddComponent<Image>().color = new Color(0.46f, 0.16f, 0.22f, 0.90f);
            delRect.gameObject.AddComponent<Button>().onClick.AddListener(() =>
            {
                try
                {
                    _repository.DeleteSong(songId);
                    SetStatus($"已删除歌曲 {song.DisplayTitle}（可点击右上角「撤销」一键恢复）");
                    RefreshCurrentTab();
                }
                catch (Exception ex) { SetStatus("删除失败：" + ex.Message); }
            });
            var delTxt = CreateText(delRect, "T", "删除", _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            StretchFull(delTxt.rectTransform);
        }

        private void LaunchSong(SongEntry song, int ratingClass, string songDir)
        {
            _rootGo.SetActive(false);
            _gameplay.LoadChartFromSongEntry(song, ratingClass, songDir, useOpeningShutter: true);
        }

        // MARK: - Tab 2: 403x717 Vertical Pack Cover & Category Manager

        private void RenderPackManagerTab()
        {
            // Left Sidebar: Categories
            var sidebar = CreateScrollList(_contentHost, "CategorySidebar", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(226f, 0f), out var sideContent);
            sidebar.GetComponent<Image>().color = new Color(0.11f, 0.09f, 0.20f, 0.92f);

            AddSidebarRow(sideContent, "＋ 新建分类", false, () =>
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

            AddSidebarRow(sideContent, "＋ 新建曲包 (403×717)", false, () =>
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

            AddSidebarRow(sideContent, "全部分类", _selectedCategoryId == "all", () => { _selectedCategoryId = "all"; RefreshCurrentTab(); });
            for (int i = 0; i < _repository.Packlist.Categories.Count; i++)
            {
                var cat = _repository.Packlist.Categories[i];
                string cid = cat.Id;
                AddSidebarRow(sideContent, cat.Title, _selectedCategoryId == cid, () => { _selectedCategoryId = cid; RefreshCurrentTab(); });
            }

            // Right Area: 403x717 Vertical Pack Cover Grid
            var mainArea = CreateScrollGrid(_contentHost, "PackCoverGrid", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(238f, 0f), Vector2.zero, new Vector2(174f, 342f), out var gridContent);
            mainArea.GetComponent<Image>().color = new Color(0.10f, 0.08f, 0.17f, 0.80f);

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
            cardGo.AddComponent<Image>().color = new Color(0.16f, 0.13f, 0.27f, 0.94f);
            cardGo.AddComponent<Outline>().effectColor = new Color(0.76f, 0.68f, 0.94f, 0.45f);

            // Exact 403:717 vertical aspect cover (154 x 274)
            var covRect = CreateRect(cardGo.transform, "Cover", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(148f, 263f));
            var covImg = covRect.gameObject.AddComponent<RawImage>();
            covImg.texture = LoadPackCoverTexture(pack);

            var title = CreateText(cardGo.transform, "Name", pack.DisplayName, _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            SetAnchored(title.rectTransform, 0.5f, 0f, 0.5f, 0f, 0f, 40f, 162f, 24f);

            string pid = pack.Id;
            // Replace Cover (EXIF + Aspect-Fill 403x717) button
            var repRect = CreateRect(cardGo.transform, "ReplaceCover", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(8f, 8f), new Vector2(96f, 26f));
            repRect.gameObject.AddComponent<Image>().color = new Color(0.32f, 0.24f, 0.52f, 0.95f);
            repRect.gameObject.AddComponent<Button>().onClick.AddListener(() => OnReplacePackCover(pid));
            var repTxt = CreateText(repRect, "T", "更换封面", _cjkFont, 12, TextAnchor.MiddleCenter, Color.white);
            StretchFull(repTxt.rectTransform);

            // Delete Pack button (hidden for default "base" pack)
            if (!string.Equals(pid, "base", StringComparison.OrdinalIgnoreCase))
            {
                var delRect = CreateRect(cardGo.transform, "DelPack", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-8f, 8f), new Vector2(54f, 26f));
                delRect.gameObject.AddComponent<Image>().color = new Color(0.48f, 0.16f, 0.24f, 0.92f);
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
            var scroll = CreateScrollList(_contentHost, "ThemeScroll", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, out var content);
            scroll.GetComponent<Image>().color = new Color(0.10f, 0.08f, 0.17f, 0.84f);

            // Top summary + Restore All + 6K compatibility toggle
            var bar = new GameObject("ThemeSummary");
            bar.transform.SetParent(content, false);
            bar.AddComponent<Image>().color = new Color(0.16f, 0.13f, 0.28f, 0.95f);
            var barLe = bar.AddComponent<LayoutElement>();
            barLe.preferredHeight = 76f;

            string bgStat = theme.State.IsGlobalBackgroundOverrideEnabled ? "全局自定义背景已启用" : "使用曲目原背景";
            string trStat = theme.State.IsGlobalTrackOverrideEnabled ? "全局自定义轨道已启用" : "使用曲目原轨道";
            var stTxt = CreateText(bar.transform, "Stat", $"当前状态：{bgStat}  |  {trStat}", _cjkFont, 16, TextAnchor.MiddleLeft, Color.white);
            SetAnchored(stTxt.rectTransform, 0f, 0.5f, 0f, 0.5f, 20f, 0f, 520f, 36f);

            CreateSimpleButton(bar.transform, theme.State.EnableSixKeyReplacementCompatibility ? "6K 切片兼容：开启" : "6K 切片兼容：关闭",
                new Vector2(560f, -19f), new Vector2(170f, 38f), () =>
                {
                    theme.SetSixKeyReplacementCompatibility(!theme.State.EnableSixKeyReplacementCompatibility);
                    _gameplay.RefreshActiveThemeOverride();
                    RefreshCurrentTab();
                });
            CreateSimpleButton(bar.transform, "选自定义背景图", new Vector2(740f, -19f), new Vector2(140f, 38f), () =>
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
            CreateSimpleButton(bar.transform, "选自定义轨道图", new Vector2(890f, -19f), new Vector2(140f, 38f), () =>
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
            CreateSimpleButton(bar.transform, "一键恢复全部默认", new Vector2(1040f, -19f), new Vector2(160f, 38f), () =>
            {
                theme.RestoreAllOverrides();
                _gameplay.RefreshActiveThemeOverride();
                SetStatus("已一键恢复全部原背景与原轨道！");
                RefreshCurrentTab();
            });

            // Quick preset bundled tracks
            AddSectionHeader(content, "内置轨道快速替换（点击即生效，兼容 4K & 6K）");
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

        // MARK: - UI Helpers

        private Image CreateToolbarButton(Transform parent, string label, Vector2 pos, Vector2 size, Action onClick)
        {
            var r = CreateRect(parent, "TopBtn_" + label, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), pos, size);
            var img = r.gameObject.AddComponent<Image>();
            img.color = new Color(0.24f, 0.19f, 0.38f, 0.95f);
            r.gameObject.AddComponent<Outline>().effectColor = new Color(0.76f, 0.68f, 0.94f, 0.45f);
            r.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var t = CreateText(r, "Label", label, _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            StretchFull(t.rectTransform);
            return img;
        }

        private void CreateSimpleButton(Transform parent, string label, Vector2 topLeftPos, Vector2 size, Action onClick)
        {
            var r = CreateRect(parent, "Btn_" + label, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), topLeftPos, size);
            r.gameObject.AddComponent<Image>().color = new Color(0.30f, 0.24f, 0.48f, 0.96f);
            r.gameObject.AddComponent<Outline>().effectColor = new Color(0.80f, 0.72f, 0.98f, 0.55f);
            r.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var t = CreateText(r, "T", label, _cjkFont, 14, TextAnchor.MiddleCenter, Color.white);
            StretchFull(t.rectTransform);
        }

        private void AddSidebarRow(Transform parent, string label, bool selected, Action onClick)
        {
            var go = new GameObject("Side_" + label);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.color = selected ? new Color(0.38f, 0.29f, 0.58f, 0.95f) : new Color(0.16f, 0.13f, 0.26f, 0.75f);
            go.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 42f;
            var txt = CreateText(go.transform, "T", label, _cjkFont, 14, TextAnchor.MiddleLeft, Color.white);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(12f, 0f);
            txt.rectTransform.offsetMax = new Vector2(-8f, 0f);
        }

        private void AddSectionHeader(Transform parent, string text)
        {
            var go = new GameObject("Header");
            go.transform.SetParent(parent, false);
            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 32f;
            var t = CreateText(go.transform, "T", text, _cjkFont, 15, TextAnchor.MiddleLeft, new Color(0.88f, 0.82f, 1f, 1f));
            StretchFull(t.rectTransform);
        }

        private Transform CreateWrapContainer(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var grid = go.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(166f, 34f);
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
            go.AddComponent<Image>().color = new Color(0.22f, 0.18f, 0.36f, 0.92f);
            go.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            var t = CreateText(go.transform, "T", label, _cjkFont, 13, TextAnchor.MiddleCenter, Color.white);
            StretchFull(t.rectTransform);
        }

        private static GameObject CreateScrollList(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, out Transform content)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            go.AddComponent<Image>().color = new Color(0.10f, 0.08f, 0.18f, 0.85f);
            go.AddComponent<RectMask2D>();
            var sr = go.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 32f;

            var cGo = new GameObject("Content");
            cGo.transform.SetParent(go.transform, false);
            var cRect = cGo.AddComponent<RectTransform>();
            cRect.anchorMin = new Vector2(0f, 1f);
            cRect.anchorMax = new Vector2(1f, 1f);
            cRect.pivot = new Vector2(0.5f, 1f);
            cRect.anchoredPosition = Vector2.zero;
            cRect.sizeDelta = Vector2.zero;

            var vlg = cGo.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 8, 8);
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = cGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.viewport = rect;
            sr.content = cRect;
            content = cGo.transform;
            return go;
        }

        private static GameObject CreateScrollGrid(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Vector2 cellSize, out Transform content)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            go.AddComponent<Image>().color = new Color(0.10f, 0.08f, 0.18f, 0.85f);
            go.AddComponent<RectMask2D>();
            var sr = go.AddComponent<ScrollRect>();
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 32f;

            var cGo = new GameObject("Content");
            cGo.transform.SetParent(go.transform, false);
            var cRect = cGo.AddComponent<RectTransform>();
            cRect.anchorMin = new Vector2(0f, 1f);
            cRect.anchorMax = new Vector2(1f, 1f);
            cRect.pivot = new Vector2(0.5f, 1f);
            cRect.anchoredPosition = Vector2.zero;
            cRect.sizeDelta = Vector2.zero;

            var grid = cGo.AddComponent<GridLayoutGroup>();
            grid.padding = new RectOffset(14, 14, 14, 14);
            grid.spacing = new Vector2(14f, 14f);
            grid.cellSize = cellSize;

            var csf = cGo.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            sr.viewport = rect;
            sr.content = cRect;
            content = cGo.transform;
            return go;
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
