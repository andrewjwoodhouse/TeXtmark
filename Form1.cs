using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using ModE.Controls;
using ModE.Core;
using ModE.Services;
using ModE.Theme;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text;
using System.Text.Json;

namespace ModE;

public partial class Form1 : Form
{
    private const string LocalAssetsHost = "textmark-local.assets";

    private readonly AppSettings _settings;
    private readonly string? _startupFilePath;
    private readonly UndoRedoManager _undoRedo = new(maxHistoryDepth: 500);
    private readonly MarkdownRenderer _renderer = new();
    private readonly ToolTip _toolTip = new()
    {
        InitialDelay = 350,
        AutoPopDelay = 4500,
        ReshowDelay = 120
    };

    private readonly System.Windows.Forms.Timer _renderTimer;
    private readonly System.Windows.Forms.Timer _scrollSyncTimer;
    private readonly System.Windows.Forms.Timer _largeStatsTimer;

    private string? _currentFilePath;
    private Encoding _currentEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    private bool _hasDocument;
    private bool _isLargeFileMode;
    private long _currentFileSizeBytes;
    private long _lastDisplayedFileSizeBytes = -1;
    private bool _isIoBusy;
    private bool _bypassClosePrompt;
    private DocumentMode _documentMode = DocumentMode.Markdown;
    private LineEndingStyle _lineEnding = LineEndingStyle.WindowsCrLf;
    private LineEndingStyle _savedLineEnding = LineEndingStyle.WindowsCrLf;
    private bool _suppressTextChanged;
    private bool _isLoaded;
    private bool _webViewReady;
    private Task? _webViewInitTask;
    private bool _hasPendingRender;
    private string? _mappedAssetDirectory;
    private int _renderGeneration;
    private int _statsGeneration;
    private long _largeContentVersion;
    private long _lastRenderedLargeVersion = -1;
    private int _lastPreviewWindowStart = -1;
    private int _lastPreviewWindowEnd = -1;
    private string? _lastRenderedText;
    private string? _lastRenderedBaseHref;
    private string _lastUndoTip = string.Empty;
    private string _lastRedoTip = string.Empty;
    private double? _pendingPreviewScrollFraction;
    private bool _previewScrollInFlight;
    private bool _isFullScreen;
    private FormWindowState _preFullScreenWindowState = FormWindowState.Normal;
    private FormBorderStyle _preFullScreenBorderStyle = FormBorderStyle.Sizable;
    private Rectangle _preFullScreenBounds;
    private CancellationTokenSource? _ioCts;
    private CoreWebView2? _subscribedCoreWebView;
    private Icon? _appIcon;

    // Chrome & menus
    private MenuStrip _menuStrip = null!;
    private FluentMenuRenderer _menuRenderer = null!;
    private ToolStripMenuItem _recentFilesMenu = null!;
    private ToolStripMenuItem _saveMenuItem = null!;
    private ToolStripMenuItem _saveAsMenuItem = null!;
    private ToolStripMenuItem _closeDocMenuItem = null!;
    private ToolStripMenuItem _exportMenuItem = null!;
    private ToolStripMenuItem _editMenu = null!;
    private ToolStripMenuItem _undoMenuItem = null!;
    private ToolStripMenuItem _redoMenuItem = null!;
    private ToolStripMenuItem _formatMenu = null!;
    private ToolStripMenuItem _crlfMenuItem = null!;
    private ToolStripMenuItem _lfMenuItem = null!;
    private ToolStripMenuItem _modeMenu = null!;
    private ToolStripMenuItem _modeMarkdownMenuItem = null!;
    private ToolStripMenuItem _modeLatexMenuItem = null!;
    private ToolStripMenuItem _modeBibTeXMenuItem = null!;
    private ToolStripMenuItem _modeRstMenuItem = null!;
    private ToolStripMenuItem _modeMermaidMenuItem = null!;
    private ToolStripMenuItem _modeGraphvizMenuItem = null!;
    private ToolStripMenuItem _modePlainTextMenuItem = null!;
    private ToolStripMenuItem _wordWrapMenuItem = null!;
    private ToolStripMenuItem _syncScrollMenuItem = null!;
    private ToolStripMenuItem _minimapMenuItem = null!;
    private ToolStripMenuItem _viewEditorMenuItem = null!;
    private ToolStripMenuItem _viewSplitMenuItem = null!;
    private ToolStripMenuItem _viewPreviewMenuItem = null!;
    private ToolStripMenuItem _fullScreenMenuItem = null!;
    private ToolStripMenuItem _themeSystemMenuItem = null!;
    private ToolStripMenuItem _themeLightMenuItem = null!;
    private ToolStripMenuItem _themeDarkMenuItem = null!;
    private ContextMenuStrip _lineEndingContextMenu = null!;
    private ContextMenuStrip _modeContextMenu = null!;

    // Command bar
    private Panel _commandBar = null!;
    private FlowLayoutPanel _leftToolbar = null!;
    private FlowLayoutPanel _rightToolbar = null!;
    private FluentButton _undoBtn = null!;
    private FluentButton _redoBtn = null!;
    private FluentButton _wrapBtn = null!;
    private FluentButton _minimapBtn = null!;
    private FluentButton _themeBtn = null!;
    private FluentButton[] _toolbarButtons = [];
    private FluentSegmentedControl _viewModeControl = null!;

    // Main workspace
    private Panel _workspaceHost = null!;
    private FluentSplitContainer _splitContainer = null!;
    private FluentSurfaceCard _editorCard = null!;
    private FluentSurfaceCard _previewCard = null!;
    private Panel _minimapHost = null!;
    private FluentSurfaceCard _minimapCard = null!;
    private DocumentMinimap _minimap = null!;
    private FluentFindBar _findBar = null!;
    private Panel _largeFileBanner = null!;
    private Label _largeFileBannerLabel = null!;
    private MarkdownEditorBox _editor = null!;
    private LargeFileEditor _largeEditor = null!;
    private Panel _editorPaddingHost = null!;
    private WebView2 _previewWebView = null!;
    private Label _previewFallbackLabel = null!;

    // Status bar
    private Panel _statusBar = null!;
    private Panel _statusDot = null!;
    private Label _statusFileLabel = null!;
    private Label _statusCaretLabel = null!;
    private Label _statusStatsLabel = null!;
    private Label _statusFileSizeLabel = null!;
    private Label _statusAtomicSaveLabel = null!;
    private Label _statusHistoryLabel = null!;
    private Label _statusModeLabel = null!;
    private Label _statusLineEndingLabel = null!;
    private Label _statusZoomLabel = null!;

    private bool IsDocumentDirty => _hasDocument
        && ((_isLargeFileMode ? _largeEditor.UndoRedo.IsDirty : _undoRedo.IsDirty) || _lineEnding != _savedLineEnding);

    private bool SupportsLivePreview => _documentMode != DocumentMode.PlainText;

    private string DefaultUntitledFileName => _documentMode switch
    {
        DocumentMode.PlainText => "Untitled.txt",
        DocumentMode.LaTeX => "Untitled.tex",
        DocumentMode.BibTeX => "Untitled.bib",
        DocumentMode.RestructuredText => "Untitled.rst",
        DocumentMode.Mermaid => "Untitled.mmd",
        DocumentMode.Graphviz => "Untitled.dot",
        _ => "Untitled.md"
    };

    public Form1() : this(AppSettings.Load(), null)
    {
    }

    public Form1(AppSettings settings, string? startupFilePath)
    {
        _settings = settings;
        _startupFilePath = startupFilePath;

        InitializeComponent();
        TryApplyExecutableIcon();
        AllowDrop = true;
        KeyPreview = true;
        Font = FluentTheme.GetUiFont(9.5f);

        _renderTimer = new System.Windows.Forms.Timer { Interval = 85 };
        _renderTimer.Tick += (_, _) =>
        {
            _renderTimer.Stop();
            if (!_hasDocument) return;

            if (_isLargeFileMode)
            {
                _minimap.SetDocumentLines(_largeEditor.Lines);
                UpdateMinimapViewportFromEditor();
                _ = UpdatePreviewContentAsync();
            }
            else
            {
                string text = _undoRedo.CurrentText;
                UpdateDocumentStats(text);
                _minimap.SetDocumentText(text);
                UpdateMinimapViewportFromEditor();
                _ = UpdatePreviewContentAsync();
            }
        };

        _scrollSyncTimer = new System.Windows.Forms.Timer { Interval = 32 };
        _scrollSyncTimer.Tick += (_, _) =>
        {
            _scrollSyncTimer.Stop();
            if (_isLargeFileMode)
            {
                _ = UpdatePreviewContentAsync();
            }
            else
            {
                _ = SyncPreviewScrollAsync();
            }
        };

        _largeStatsTimer = new System.Windows.Forms.Timer { Interval = 600 };
        _largeStatsTimer.Tick += (_, _) =>
        {
            _largeStatsTimer.Stop();
            if (_hasDocument && _isLargeFileMode)
            {
                _ = UpdateLargeDocumentStatsAsync();
            }
        };

        SuspendLayout();
        try
        {
            BuildUi();
            WireEvents();
            ApplyTheme();

            SetViewMode(_settings.ViewMode, save: false);
            ApplyEditorFont();
            UpdateWordWrap(_settings.WordWrap, save: false);
            UpdateSyncScroll(_settings.SyncScroll, save: false);
            UpdateMinimapVisible(_settings.ShowMinimap, save: false);

            SetNoDocumentState();
        }
        finally
        {
            ResumeLayout(performLayout: true);
        }

        if (!string.IsNullOrEmpty(_startupFilePath) && File.Exists(_startupFilePath))
        {
            _ = LoadFileFromPathAsync(_startupFilePath);
        }
    }

    private void BuildUi()
    {
        _menuRenderer = new FluentMenuRenderer(FluentTheme.Current);
        BuildMenuStrip();
        BuildCommandBar();
        BuildStatusBar();
        BuildWorkspace();

        // Dock order matters in WinForms: Fill first, then Bottom, then Top from inner to outer.
        Controls.Add(_workspaceHost);
        Controls.Add(_statusBar);
        Controls.Add(_commandBar);
        Controls.Add(_menuStrip);
        MainMenuStrip = _menuStrip;
    }

    private void BuildMenuStrip()
    {
        _menuStrip = new MenuStrip
        {
            Dock = DockStyle.Top,
            Renderer = _menuRenderer,
            Padding = new Padding(8, 3, 8, 2),
            Font = FluentTheme.GetUiFont(9.25f),
            GripStyle = ToolStripGripStyle.Hidden
        };

        // File menu
        var fileMenu = new ToolStripMenuItem("&File");
        var newItem = new ToolStripMenuItem("&New Markdown", null, (_, _) => _ = NewDocumentAsync(DocumentMode.Markdown)) { ShortcutKeys = Keys.Control | Keys.N };
        var newLatexItem = new ToolStripMenuItem("New &LaTeX", null, (_, _) => _ = NewDocumentAsync(DocumentMode.LaTeX)) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.L };
        var newBibItem = new ToolStripMenuItem("New &BibTeX", null, (_, _) => _ = NewDocumentAsync(DocumentMode.BibTeX));
        var newRstItem = new ToolStripMenuItem("New &reStructuredText", null, (_, _) => _ = NewDocumentAsync(DocumentMode.RestructuredText));
        var newMermaidItem = new ToolStripMenuItem("New &Mermaid Diagram", null, (_, _) => _ = NewDocumentAsync(DocumentMode.Mermaid));
        var newGraphvizItem = new ToolStripMenuItem("New &Graphviz Diagram", null, (_, _) => _ = NewDocumentAsync(DocumentMode.Graphviz));
        var newPlainTextItem = new ToolStripMenuItem("New Plain &Text", null, (_, _) => _ = NewDocumentAsync(DocumentMode.PlainText)) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.N };
        var openItem = new ToolStripMenuItem("&Open...", null, (_, _) => _ = OpenDocumentAsync()) { ShortcutKeys = Keys.Control | Keys.O };
        _recentFilesMenu = new ToolStripMenuItem("Open &Recent");
        _saveMenuItem = new ToolStripMenuItem("&Save", null, (_, _) => _ = SaveDocumentAsync()) { ShortcutKeys = Keys.Control | Keys.S };
        _saveAsMenuItem = new ToolStripMenuItem("Save &As...", null, (_, _) => _ = SaveDocumentAsAsync()) { ShortcutKeys = Keys.Control | Keys.Shift | Keys.S };
        _closeDocMenuItem = new ToolStripMenuItem("&Close Document", null, (_, _) => _ = CloseDocumentAsync()) { ShortcutKeys = Keys.Control | Keys.W };
        _exportMenuItem = new ToolStripMenuItem("&Export...", null, (_, _) => ExportDocument());
        var exitItem = new ToolStripMenuItem("E&xit", null, (_, _) => Close()) { ShortcutKeys = Keys.Alt | Keys.F4 };

        fileMenu.DropDownItems.AddRange([
            newItem,
            newLatexItem,
            newBibItem,
            newRstItem,
            newMermaidItem,
            newGraphvizItem,
            newPlainTextItem,
            new ToolStripSeparator(),
            openItem,
            _recentFilesMenu,
            new ToolStripSeparator(),
            _saveMenuItem,
            _saveAsMenuItem,
            _closeDocMenuItem,
            new ToolStripSeparator(),
            _exportMenuItem,
            new ToolStripSeparator(),
            exitItem
        ]);

        // Edit menu
        _editMenu = new ToolStripMenuItem("&Edit");
        _undoMenuItem = new ToolStripMenuItem("&Undo", null, (_, _) => PerformUndo()) { ShortcutKeys = Keys.Control | Keys.Z };
        _redoMenuItem = new ToolStripMenuItem("&Redo", null, (_, _) => PerformRedo()) { ShortcutKeys = Keys.Control | Keys.Y };
        var cutItem = new ToolStripMenuItem("Cu&t", null, (_, _) => PerformCut()) { ShortcutKeyDisplayString = "Ctrl+X" };
        var copyItem = new ToolStripMenuItem("&Copy", null, (_, _) => PerformCopy()) { ShortcutKeyDisplayString = "Ctrl+C" };
        var pasteItem = new ToolStripMenuItem("&Paste", null, (_, _) => PasteFromClipboard()) { ShortcutKeyDisplayString = "Ctrl+V" };
        var selectAllItem = new ToolStripMenuItem("Select &All", null, (_, _) => PerformSelectAll()) { ShortcutKeyDisplayString = "Ctrl+A" };
        var findItem = new ToolStripMenuItem("&Find...", null, (_, _) => OpenFindBar(showReplace: false)) { ShortcutKeys = Keys.Control | Keys.F };
        var replaceItem = new ToolStripMenuItem("&Replace...", null, (_, _) => OpenFindBar(showReplace: true)) { ShortcutKeys = Keys.Control | Keys.H };

        var lineEndingMenu = new ToolStripMenuItem("Line &Endings");
        _crlfMenuItem = new ToolStripMenuItem("&Windows (CRLF)", null, (_, _) => SetLineEndingStyle(LineEndingStyle.WindowsCrLf));
        _lfMenuItem = new ToolStripMenuItem("&Unix (LF)", null, (_, _) => SetLineEndingStyle(LineEndingStyle.UnixLf));
        lineEndingMenu.DropDownItems.AddRange([_crlfMenuItem, _lfMenuItem]);

        _editMenu.DropDownItems.AddRange([
            _undoMenuItem,
            _redoMenuItem,
            new ToolStripSeparator(),
            cutItem,
            copyItem,
            pasteItem,
            selectAllItem,
            new ToolStripSeparator(),
            findItem,
            replaceItem,
            new ToolStripSeparator(),
            lineEndingMenu
        ]);

        // Format menu (populated dynamically per active DocumentMode)
        _formatMenu = new ToolStripMenuItem("F&ormat");
        RebuildFormatMenu();

        // View menu
        var viewMenu = new ToolStripMenuItem("&View");
        _modeMenu = new ToolStripMenuItem("Document &Mode");
        _modeMarkdownMenuItem = new ToolStripMenuItem("&Markdown", null, (_, _) => ApplyDocumentMode(DocumentMode.Markdown));
        _modeLatexMenuItem = new ToolStripMenuItem("&LaTeX", null, (_, _) => ApplyDocumentMode(DocumentMode.LaTeX));
        _modeBibTeXMenuItem = new ToolStripMenuItem("&BibTeX", null, (_, _) => ApplyDocumentMode(DocumentMode.BibTeX));
        _modeRstMenuItem = new ToolStripMenuItem("&reStructuredText", null, (_, _) => ApplyDocumentMode(DocumentMode.RestructuredText));
        _modeMermaidMenuItem = new ToolStripMenuItem("Mermaid &Diagram", null, (_, _) => ApplyDocumentMode(DocumentMode.Mermaid));
        _modeGraphvizMenuItem = new ToolStripMenuItem("&Graphviz Diagram", null, (_, _) => ApplyDocumentMode(DocumentMode.Graphviz));
        _modePlainTextMenuItem = new ToolStripMenuItem("&Plain Text", null, (_, _) => ApplyDocumentMode(DocumentMode.PlainText));
        _modeMenu.DropDownItems.AddRange([
            _modeMarkdownMenuItem,
            _modeLatexMenuItem,
            _modeBibTeXMenuItem,
            _modeRstMenuItem,
            _modeMermaidMenuItem,
            _modeGraphvizMenuItem,
            _modePlainTextMenuItem
        ]);

        _viewEditorMenuItem = new ToolStripMenuItem("&Editor Only", null, (_, _) => SetViewMode(EditorViewMode.Editor)) { ShortcutKeys = Keys.Control | Keys.Alt | Keys.D1 };
        _viewSplitMenuItem = new ToolStripMenuItem("&Split View", null, (_, _) => SetViewMode(EditorViewMode.Split)) { ShortcutKeys = Keys.Control | Keys.Alt | Keys.D2 };
        _viewPreviewMenuItem = new ToolStripMenuItem("&Preview Only", null, (_, _) => SetViewMode(EditorViewMode.Preview)) { ShortcutKeys = Keys.Control | Keys.Alt | Keys.D3 };
        _fullScreenMenuItem = new ToolStripMenuItem("&Full Screen", null, (_, _) => ToggleFullScreen()) { ShortcutKeys = Keys.F11 };

        _wordWrapMenuItem = new ToolStripMenuItem("&Word Wrap", null, (_, _) => UpdateWordWrap(!_settings.WordWrap)) { ShortcutKeys = Keys.Alt | Keys.Z };
        _syncScrollMenuItem = new ToolStripMenuItem("S&ync Scroll", null, (_, _) => UpdateSyncScroll(!_settings.SyncScroll));
        _minimapMenuItem = new ToolStripMenuItem("Document &Overview Bar", null, (_, _) => UpdateMinimapVisible(!_settings.ShowMinimap)) { ShortcutKeys = Keys.Control | Keys.M };

        var zoomInItem = new ToolStripMenuItem("Zoom &In", null, (_, _) => ChangeFontSize(1f)) { ShortcutKeys = Keys.Control | Keys.Oemplus };
        var zoomOutItem = new ToolStripMenuItem("Zoom &Out", null, (_, _) => ChangeFontSize(-1f)) { ShortcutKeys = Keys.Control | Keys.OemMinus };
        var zoomResetItem = new ToolStripMenuItem("&Reset Zoom", null, (_, _) => ResetFontSize()) { ShortcutKeys = Keys.Control | Keys.D0 };

        var themeMenu = new ToolStripMenuItem("&Theme");
        _themeSystemMenuItem = new ToolStripMenuItem("Use &System Setting", null, (_, _) => SetThemeMode(AppThemeMode.System));
        _themeLightMenuItem = new ToolStripMenuItem("&Light", null, (_, _) => SetThemeMode(AppThemeMode.Light));
        _themeDarkMenuItem = new ToolStripMenuItem("&Dark", null, (_, _) => SetThemeMode(AppThemeMode.Dark));
        themeMenu.DropDownItems.AddRange([_themeSystemMenuItem, _themeLightMenuItem, _themeDarkMenuItem]);

        viewMenu.DropDownItems.AddRange([
            _modeMenu,
            new ToolStripSeparator(),
            _viewEditorMenuItem,
            _viewSplitMenuItem,
            _viewPreviewMenuItem,
            new ToolStripSeparator(),
            _fullScreenMenuItem,
            new ToolStripSeparator(),
            _wordWrapMenuItem,
            _syncScrollMenuItem,
            _minimapMenuItem,
            new ToolStripSeparator(),
            zoomInItem,
            zoomOutItem,
            zoomResetItem,
            new ToolStripSeparator(),
            themeMenu
        ]);

        // Help menu
        var helpMenu = new ToolStripMenuItem("&Help");
        var aboutItem = new ToolStripMenuItem("&About...", null, (_, _) => ShowAboutDialog());
        helpMenu.DropDownItems.Add(aboutItem);

        _menuStrip.Items.AddRange([fileMenu, _editMenu, _formatMenu, viewMenu, helpMenu]);
        RebuildRecentFilesMenu();

        // Status bar context menus (styled with the shared FluentMenuRenderer)
        _lineEndingContextMenu = new ContextMenuStrip { Renderer = _menuRenderer, Font = FluentTheme.GetUiFont(9f) };
        _lineEndingContextMenu.Items.Add("Windows (CRLF)", null, (_, _) => SetLineEndingStyle(LineEndingStyle.WindowsCrLf));
        _lineEndingContextMenu.Items.Add("Unix (LF)", null, (_, _) => SetLineEndingStyle(LineEndingStyle.UnixLf));

        _modeContextMenu = new ContextMenuStrip { Renderer = _menuRenderer, Font = FluentTheme.GetUiFont(9f) };
        _modeContextMenu.Items.Add("Markdown", null, (_, _) => ApplyDocumentMode(DocumentMode.Markdown));
        _modeContextMenu.Items.Add("LaTeX", null, (_, _) => ApplyDocumentMode(DocumentMode.LaTeX));
        _modeContextMenu.Items.Add("BibTeX", null, (_, _) => ApplyDocumentMode(DocumentMode.BibTeX));
        _modeContextMenu.Items.Add("reStructuredText", null, (_, _) => ApplyDocumentMode(DocumentMode.RestructuredText));
        _modeContextMenu.Items.Add("Mermaid", null, (_, _) => ApplyDocumentMode(DocumentMode.Mermaid));
        _modeContextMenu.Items.Add("Graphviz", null, (_, _) => ApplyDocumentMode(DocumentMode.Graphviz));
        _modeContextMenu.Items.Add("Plain Text", null, (_, _) => ApplyDocumentMode(DocumentMode.PlainText));
    }

    private void BuildCommandBar()
    {
        _commandBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 44,
            Padding = new Padding(10, 6, 10, 6)
        };
        _commandBar.Paint += CommandBar_Paint;

        _leftToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoScroll = false,
            Padding = Padding.Empty,
            Margin = Padding.Empty,
            BackColor = Color.Transparent
        };

        _rightToolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6, 0, 0, 0),
            Margin = Padding.Empty,
            BackColor = Color.Transparent
        };

        // History group
        _undoBtn = CreateToolbarButton("\uE7A7", "Undo (Ctrl+Z)", () => PerformUndo());
        _redoBtn = CreateToolbarButton("\uE7A6", "Redo (Ctrl+Y)", () => PerformRedo());

        _leftToolbar.Controls.AddRange([
            _undoBtn, _redoBtn
        ]);

        // Right side: View mode segmented control + Word wrap + Theme switcher
        _viewModeControl = new FluentSegmentedControl
        {
            Size = new Size(224, 30),
            Margin = new Padding(0, 0, 6, 0)
        };
        _viewModeControl.SetItems([
            new FluentSegmentItem("\uE70F", "Edit", "Editor only (Ctrl+Alt+1)"),
            new FluentSegmentItem("\uF246", "Split", "Split view (Ctrl+Alt+2)"),
            new FluentSegmentItem("\uE890", "Preview", "Preview only (Ctrl+Alt+3)")
        ]);
        _viewModeControl.SelectedIndexChanged += (_, _) =>
        {
            SetViewMode((EditorViewMode)_viewModeControl.SelectedIndex);
        };
        _toolTip.SetToolTip(_viewModeControl, "Switch between Editor, Split, and Preview modes");

        _wrapBtn = new FluentButton
        {
            IconGlyph = "\uE751",
            IsToggle = true,
            Size = new Size(32, 30),
            Margin = new Padding(0, 0, 2, 0)
        };
        _wrapBtn.Click += (_, _) => UpdateWordWrap(_wrapBtn.IsChecked);
        _toolTip.SetToolTip(_wrapBtn, "Toggle Word Wrap (Alt+Z)");

        _minimapBtn = new FluentButton
        {
            IconGlyph = "\uE90D",
            IsToggle = true,
            Size = new Size(32, 30),
            Margin = new Padding(0, 0, 2, 0)
        };
        _minimapBtn.Click += (_, _) => UpdateMinimapVisible(_minimapBtn.IsChecked);
        _toolTip.SetToolTip(_minimapBtn, "Toggle Document Overview Bar (Ctrl+M)");

        _themeBtn = new FluentButton
        {
            IconGlyph = "\uE793",
            Size = new Size(32, 30),
            Margin = new Padding(0)
        };
        _themeBtn.Click += (_, _) => CycleThemeMode();
        _toolTip.SetToolTip(_themeBtn, "Cycle Theme (System / Light / Dark)");

        _rightToolbar.Controls.AddRange([_viewModeControl, _wrapBtn, _minimapBtn, _themeBtn]);

        _toolbarButtons =
        [
            _undoBtn, _redoBtn,
            _wrapBtn, _minimapBtn, _themeBtn
        ];

        _commandBar.Controls.Add(_leftToolbar);
        _commandBar.Controls.Add(_rightToolbar);
    }

    private FluentButton CreateToolbarButton(
        string glyph,
        string tooltip,
        Action onClick,
        int width = 32,
        Font? customFont = null)
    {
        var btn = new FluentButton
        {
            IconGlyph = glyph,
            Size = new Size(width, 30),
            CustomGlyphFont = customFont
        };
        btn.Click += (_, _) => onClick();
        _toolTip.SetToolTip(btn, tooltip);
        return btn;
    }

    private void BuildWorkspace()
    {
        _workspaceHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(10, 8, 10, 8)
        };

        _splitContainer = new FluentSplitContainer
        {
            Size = new Size(1000, 600),
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            Panel1MinSize = 0,
            Panel2MinSize = 0
        };

        // Editor surface card
        _editorCard = new FluentSurfaceCard("MARKDOWN")
        {
            Dock = DockStyle.Fill,
            HeaderBadge = "UTF-8"
        };

        _findBar = new FluentFindBar();
        _findBar.FindRequested += (_, forward) => FindNext(forward);
        _findBar.ReplaceRequested += (_, _) => ReplaceCurrent();
        _findBar.ReplaceAllRequested += (_, _) => ReplaceAll();
        _findBar.CloseRequested += (_, _) => CloseFindBar();

        _largeFileBanner = new Panel
        {
            Dock = DockStyle.Top,
            Height = 28,
            Padding = new Padding(12, 0, 12, 0),
            Visible = false
        };
        _largeFileBanner.Paint += LargeFileBanner_Paint;

        _largeFileBannerLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = FluentTheme.GetUiFont(8.5f)
        };
        _largeFileBanner.Controls.Add(_largeFileBannerLabel);

        _editorPaddingHost = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(4, 12, 4, 12)
        };

        _editor = new MarkdownEditorBox
        {
            Dock = DockStyle.Fill
        };

        _largeEditor = new LargeFileEditor
        {
            Dock = DockStyle.Fill,
            Visible = false
        };

        _editorPaddingHost.Controls.Add(_editor);
        _editorCard.ContentHost.Controls.Add(_largeEditor);
        _editorCard.ContentHost.Controls.Add(_editorPaddingHost);
        _editorCard.ContentHost.Controls.Add(_largeFileBanner);
        _editorCard.ContentHost.Controls.Add(_findBar);

        // Preview surface card
        _previewCard = new FluentSurfaceCard("PREVIEW")
        {
            Dock = DockStyle.Fill,
            HeaderBadge = "Live"
        };

        _previewWebView = new WebView2
        {
            Dock = DockStyle.Fill
        };

        _previewFallbackLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = false,
            Padding = new Padding(24),
            Font = FluentTheme.GetUiFont(10f)
        };

        _previewCard.ContentHost.Controls.Add(_previewWebView);
        _previewCard.ContentHost.Controls.Add(_previewFallbackLabel);

        // Right-hand scrollable document overview bar (minimap)
        _minimapHost = new Panel
        {
            Dock = DockStyle.Right,
            Width = 122,
            Padding = new Padding(8, 0, 0, 0)
        };

        _minimapCard = new FluentSurfaceCard("MAP")
        {
            Dock = DockStyle.Fill,
            HeaderBadge = "0%"
        };

        _minimap = new DocumentMinimap
        {
            Dock = DockStyle.Fill
        };
        _minimapCard.ContentHost.Controls.Add(_minimap);
        _minimapHost.Controls.Add(_minimapCard);

        _splitContainer.Panel1.Controls.Add(_editorCard);
        _splitContainer.Panel2.Controls.Add(_previewCard);

        // Dock Fill first, then Dock Right so the minimap reserves the right edge cleanly.
        _workspaceHost.Controls.Add(_splitContainer);
        _workspaceHost.Controls.Add(_minimapHost);
    }

    private void BuildStatusBar()
    {
        _statusBar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 28,
            Padding = new Padding(12, 0, 12, 0)
        };
        _statusBar.Paint += StatusBar_Paint;

        var leftStatus = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 5, 0, 0),
            BackColor = Color.Transparent
        };

        _statusDot = new Panel
        {
            Size = new Size(8, 8),
            Margin = new Padding(0, 5, 7, 0),
            BackColor = Color.Transparent
        };
        _statusDot.Paint += StatusDot_Paint;

        Font statusFont = FluentTheme.GetUiFont(8.5f);

        _statusFileLabel = new Label
        {
            AutoSize = true,
            Font = statusFont,
            Text = "Untitled.md"
        };

        leftStatus.Controls.AddRange([_statusDot, _statusFileLabel]);

        var rightStatus = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 5, 0, 0),
            BackColor = Color.Transparent
        };

        _statusCaretLabel = CreateStatusLabel(statusFont, "Ln 1, Col 1");
        _statusStatsLabel = CreateStatusLabel(statusFont, "0 words • 0 chars • 1 lines");
        _statusFileSizeLabel = CreateStatusLabel(statusFont, "0 Bytes");
        _toolTip.SetToolTip(_statusFileSizeLabel, "File size: 0 Bytes");

        _statusAtomicSaveLabel = CreateStatusLabel(FluentTheme.GetUiFont(8.5f, FontStyle.Bold), "Atomic Save: ON");
        _statusAtomicSaveLabel.Visible = false;
        _toolTip.SetToolTip(
            _statusAtomicSaveLabel,
            "Crash-safe atomic saving is active for large files (≥ 1 MiB): writes to a temporary file before replacing the target.");

        _statusHistoryLabel = CreateStatusLabel(statusFont, "Undo: 0 / Redo: 0");

        _statusModeLabel = CreateStatusLabel(statusFont, "Markdown");
        _statusModeLabel.Cursor = Cursors.Hand;
        _toolTip.SetToolTip(_statusModeLabel, "Click to switch between Markdown, LaTeX, and Plain Text mode");
        _statusModeLabel.Click += (_, _) => ShowStatusMenu(_modeContextMenu, _statusModeLabel);

        _statusLineEndingLabel = CreateStatusLabel(statusFont, "Windows (CRLF)");
        _statusLineEndingLabel.Cursor = Cursors.Hand;
        _toolTip.SetToolTip(_statusLineEndingLabel, "Click to switch line endings (Windows CRLF / Unix LF)");
        _statusLineEndingLabel.Click += (_, _) => ShowStatusMenu(_lineEndingContextMenu, _statusLineEndingLabel);

        _statusZoomLabel = CreateStatusLabel(statusFont, "100%");

        rightStatus.Controls.AddRange([
            _statusCaretLabel,
            _statusStatsLabel,
            _statusFileSizeLabel,
            _statusAtomicSaveLabel,
            _statusHistoryLabel,
            _statusModeLabel,
            _statusLineEndingLabel,
            _statusZoomLabel
        ]);

        _statusBar.Controls.Add(rightStatus);
        _statusBar.Controls.Add(leftStatus);
    }

    private static Label CreateStatusLabel(Font font, string text) => new()
    {
        AutoSize = true,
        Font = font,
        Text = text,
        Margin = new Padding(14, 0, 0, 0)
    };

    private void WireEvents()
    {
        Load += (_, _) =>
        {
            ApplySplitRatio();
            _isLoaded = true;
            Win11WindowChrome.ApplyToForm(this, FluentTheme.Current);
            if (_hasPendingRender || (_hasDocument && SupportsLivePreview && _settings.ViewMode != EditorViewMode.Editor))
            {
                _ = EnsureWebViewInitializedAsync();
            }
        };

        Shown += (_, _) =>
        {
            if (_hasDocument)
            {
                ApplySplitRatio();
                UpdateMinimapViewportFromEditor();
                FocusActiveEditor();
            }
        };

        FormClosing += Form1_FormClosing;
        DragEnter += Form1_DragEnter;
        DragDrop += Form1_DragDrop;

        _splitContainer.SplitterMoved += (_, _) =>
        {
            if (_isLoaded && _settings.ViewMode == EditorViewMode.Split && _splitContainer.Width > 0)
            {
                _settings.SplitRatio = Math.Clamp((double)_splitContainer.SplitterDistance / _splitContainer.Width, 0.2, 0.8);
            }
        };

        _editor.TextChanged += Editor_TextChanged;
        _editor.Resize += (_, _) => UpdateMinimapViewportFromEditor();
        _editor.CaretPositionChanged += (_, _) =>
        {
            UpdateCaretStatus();
            UpdateMinimapViewportFromEditor();
        };
        _editor.UndoRequested += (_, _) => PerformUndo();
        _editor.RedoRequested += (_, _) => PerformRedo();
        _editor.PasteRequested += (_, _) => PasteFromClipboard();
        _editor.SmartEditRequested += (_, args) => ApplyEditResult(args.Result, args.Description);
        _editor.ViewportScrolled += (_, _) =>
        {
            UpdateMinimapViewportFromEditor();
            if (_settings.SyncScroll && _settings.ViewMode == EditorViewMode.Split && _webViewReady)
            {
                _scrollSyncTimer.Stop();
                _scrollSyncTimer.Start();
            }
        };

        _largeEditor.ContentChanged += (_, _) =>
        {
            _largeContentVersion++;
            _renderTimer.Stop();
            _renderTimer.Interval = 220;
            _renderTimer.Start();
            _largeStatsTimer.Stop();
            _largeStatsTimer.Start();
        };
        _largeEditor.Resize += (_, _) => UpdateMinimapViewportFromEditor();
        _largeEditor.CaretPositionChanged += (_, _) =>
        {
            UpdateCaretStatus();
            UpdateMinimapViewportFromEditor();
        };
        _largeEditor.ViewportScrolled += (_, _) =>
        {
            UpdateMinimapViewportFromEditor();
            if (SupportsLivePreview && _settings.ViewMode == EditorViewMode.Split && _webViewReady)
            {
                _scrollSyncTimer.Stop();
                _scrollSyncTimer.Interval = 110;
                _scrollSyncTimer.Start();
            }
        };
        _largeEditor.UndoRedoStateChanged += (_, _) => UpdateHistoryAndTitleUi();

        _minimap.ScrollFractionRequested += Minimap_ScrollFractionRequested;

        _undoRedo.StateChanged += (_, _) => UpdateHistoryAndTitleUi();
        FluentTheme.ThemeChanged += OnFluentThemeChanged;
    }

    private void OnFluentThemeChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            BeginInvoke(ApplyTheme);
        }
        else
        {
            ApplyTheme();
        }
    }

    private Task EnsureWebViewInitializedAsync()
    {
        if (_webViewReady || IsDisposed || _previewFallbackLabel.Visible)
        {
            return Task.CompletedTask;
        }

        _webViewInitTask ??= InitializeWebViewAsync();
        return _webViewInitTask;
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            string userDataFolder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TeXtmark",
                "WebView2");

            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: userDataFolder);

            if (IsDisposed)
            {
                return;
            }

            await _previewWebView.EnsureCoreWebView2Async(env);

            if (IsDisposed || _previewWebView.CoreWebView2 is null)
            {
                return;
            }

            _previewWebView.DefaultBackgroundColor = FluentTheme.Current.SurfacePrimary;
            CoreWebView2 core = _previewWebView.CoreWebView2;
            _subscribedCoreWebView = core;

            core.Settings.AreDefaultContextMenusEnabled = true;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += CoreWebView_WebResourceRequested;
            core.WebMessageReceived += CoreWebView_WebMessageReceived;
            core.NavigationCompleted += CoreWebView_NavigationCompleted;
            core.NewWindowRequested += CoreWebView_NewWindowRequested;
            core.NavigationStarting += CoreWebView_NavigationStarting;

            UpdateVirtualHostMapping();
            _hasPendingRender = true;
            _previewWebView.NavigateToString(MarkdownRenderer.BuildShellHtml(FluentTheme.Current));
        }
        catch (Exception ex)
        {
            if (IsDisposed)
            {
                return;
            }

            _previewWebView.Visible = false;
            _previewFallbackLabel.Visible = true;
            _previewFallbackLabel.Text =
                "Live HTML preview requires the Microsoft Edge WebView2 Runtime.\r\n\r\n" +
                $"Details: {ex.Message}";
        }
    }

    private async void CoreWebView_NavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (IsDisposed || !args.IsSuccess)
        {
            return;
        }

        _webViewReady = true;
        await ApplyPreviewThemeAsync();
        await UpdatePreviewZoomAsync();
        if (_hasPendingRender)
        {
            await UpdatePreviewContentAsync();
        }
    }

    private void CoreWebView_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        if (_subscribedCoreWebView is null)
        {
            return;
        }

        string uri = args.Request.Uri;
        (Stream? content, string contentType) = KaTeXAssetProvider.TryOpenAsset(uri);
        if (content is not null)
        {
            string headers = $"Content-Type: {contentType}\r\nAccess-Control-Allow-Origin: *\r\nCache-Control: max-age=31536000";
            args.Response = _subscribedCoreWebView.Environment.CreateWebResourceResponse(content, 200, "OK", headers);
            return;
        }

        // Allow local document images served through our scoped virtual host and inline data/blob URLs.
        if (uri.StartsWith($"https://{LocalAssetsHost}/", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Enforce 100% offline preview: block all outbound remote HTTP/HTTPS sub-resource requests.
        if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            args.Response = _subscribedCoreWebView.Environment.CreateWebResourceResponse(
                Stream.Null,
                403,
                "Blocked by Offline Mode",
                "Content-Type: text/plain");
        }
    }

    private static void CoreWebView_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        OpenExternalUrl(args.Uri);
    }

    private static void CoreWebView_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs args)
    {
        string uri = args.Uri;
        if (uri.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        args.Cancel = true;
        if (uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            if (!uri.StartsWith($"https://{LocalAssetsHost}/", StringComparison.OrdinalIgnoreCase)
                && !uri.StartsWith(KaTeXAssetProvider.BaseUrl, StringComparison.OrdinalIgnoreCase))
            {
                OpenExternalUrl(uri);
            }
        }
    }

    private void CoreWebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (IsDisposed)
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(e.WebMessageAsJson);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("type", out JsonElement typeProp))
            {
                return;
            }

            string? type = typeProp.GetString();
            if (type == "toggleFullScreen")
            {
                ToggleFullScreen();
            }
            else if (type == "openExternal" && root.TryGetProperty("url", out JsonElement urlProp))
            {
                OpenExternalUrl(urlProp.GetString());
            }
            else if (type == "toggleCheckbox" && _documentMode == DocumentMode.Markdown && root.TryGetProperty("line", out JsonElement lineProp))
            {
                int line = lineProp.GetInt32();
                if (_isLargeFileMode)
                {
                    int actualLine = Math.Max(0, _lastPreviewWindowStart) + line;
                    _largeEditor.ToggleTaskCheckboxAtLine(actualLine);
                }
                else
                {
                    EditResult? toggled = MarkdownEditHelper.ToggleTaskCheckboxAtLine(_undoRedo.CurrentText, line);
                    if (toggled.HasValue)
                    {
                        ApplyEditResult(toggled.Value, "Toggle task");
                    }
                }
            }
            else if (type == "previewScrolled"
                && _settings.ViewMode == EditorViewMode.Preview
                && root.TryGetProperty("fraction", out JsonElement fracProp)
                && root.TryGetProperty("viewportRatio", out JsonElement ratioProp))
            {
                double frac = fracProp.GetDouble();
                double ratio = ratioProp.GetDouble();
                _minimap.SetViewportByFraction(frac, ratio);
                _minimapCard.HeaderBadge = $"{(int)Math.Round(frac * 100)}%";
            }
        }
        catch
        {
            // Ignore malformed messages from preview script.
        }
    }

    private static void OpenExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return;
        }

        if (uri.Scheme is not ("http" or "https" or "mailto"))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            // Ignore if default browser cannot be launched.
        }
    }

    private void UpdateVirtualHostMapping()
    {
        if (_previewWebView.CoreWebView2 is null)
        {
            return;
        }

        string? directory = !string.IsNullOrEmpty(_currentFilePath)
            ? Path.GetDirectoryName(_currentFilePath)
            : null;

        if (string.Equals(_mappedAssetDirectory, directory, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        try
        {
            if (!string.IsNullOrEmpty(_mappedAssetDirectory))
            {
                _previewWebView.CoreWebView2.ClearVirtualHostNameToFolderMapping(LocalAssetsHost);
            }

            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
            {
                _previewWebView.CoreWebView2.SetVirtualHostNameToFolderMapping(
                    LocalAssetsHost,
                    directory,
                    CoreWebView2HostResourceAccessKind.Allow);
                _mappedAssetDirectory = directory;
            }
            else
            {
                _mappedAssetDirectory = null;
            }
        }
        catch
        {
            _mappedAssetDirectory = null;
        }
    }

    private async Task UpdatePreviewContentAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        // Skip rendering when no document is loaded, in Plain Text mode, or while preview is hidden.
        if (!_hasDocument || !SupportsLivePreview || _settings.ViewMode == EditorViewMode.Editor)
        {
            _hasPendingRender = _hasDocument && SupportsLivePreview;
            return;
        }

        if (!_webViewReady || _previewWebView.CoreWebView2 is null)
        {
            _hasPendingRender = true;
            if (_isLoaded)
            {
                _ = EnsureWebViewInitializedAsync();
            }

            return;
        }

        _hasPendingRender = false;
        UpdateVirtualHostMapping();

        string baseHref = !string.IsNullOrEmpty(_mappedAssetDirectory)
            ? $"https://{LocalAssetsHost}/"
            : string.Empty;

        DocumentMode renderMode = _documentMode;
        string? baseDirectory = _mappedAssetDirectory;
        string modeArgJson = renderMode switch
        {
            DocumentMode.LaTeX => "\"latex\"",
            DocumentMode.BibTeX => "\"bibtex\"",
            DocumentMode.RestructuredText => "\"rst\"",
            DocumentMode.Mermaid => "\"mermaid\"",
            DocumentMode.Graphviz => "\"graphviz\"",
            _ => "\"markdown\""
        };

        if (_isLargeFileMode)
        {
            (string sliceSource, int startLine, int endLine, int totalLines) = _largeEditor.GetMarkdownPreviewWindow();
            if (startLine == _lastPreviewWindowStart
                && endLine == _lastPreviewWindowEnd
                && _largeContentVersion == _lastRenderedLargeVersion
                && string.Equals(baseHref, _lastRenderedBaseHref, StringComparison.Ordinal))
            {
                return;
            }

            int largeGen = ++_renderGeneration;
            string bannerHtml =
                $"<div class=\"large-preview-banner\">Large file preview — showing lines {startLine + 1:N0} – {endLine + 1:N0} of {totalLines:N0}</div>";
            string renderedSlice = await Task.Run(() =>
                bannerHtml + RenderPreviewFragment(sliceSource, renderMode, baseDirectory));

            if (IsDisposed || largeGen != _renderGeneration || !_webViewReady || _previewWebView.CoreWebView2 is null || !_isLargeFileMode)
            {
                return;
            }

            string sliceJson = JsonSerializer.Serialize(renderedSlice);
            string largeBaseJson = JsonSerializer.Serialize(baseHref);
            try
            {
                await _previewWebView.ExecuteScriptAsync($"window.updateMarkdownContent({sliceJson}, {largeBaseJson}, {modeArgJson});");
                _lastPreviewWindowStart = startLine;
                _lastPreviewWindowEnd = endLine;
                _lastRenderedLargeVersion = _largeContentVersion;
                _lastRenderedBaseHref = baseHref;
            }
            catch
            {
                // Ignore transient script errors if window is closing.
            }

            return;
        }

        string sourceText = _undoRedo.CurrentText;

        if (ReferenceEquals(sourceText, _lastRenderedText)
            && string.Equals(baseHref, _lastRenderedBaseHref, StringComparison.Ordinal))
        {
            return;
        }

        int generation = ++_renderGeneration;

        // Offload parsing and HTML generation off the UI thread.
        string htmlFragment = await Task.Run(() =>
            RenderPreviewFragment(sourceText, renderMode, baseDirectory));

        if (IsDisposed || generation != _renderGeneration || !_webViewReady || _previewWebView.CoreWebView2 is null)
        {
            return;
        }

        string htmlJson = JsonSerializer.Serialize(htmlFragment);
        string baseJson = JsonSerializer.Serialize(baseHref);

        try
        {
            await _previewWebView.ExecuteScriptAsync($"window.updateMarkdownContent({htmlJson}, {baseJson}, {modeArgJson});");
            _lastRenderedText = sourceText;
            _lastRenderedBaseHref = baseHref;
        }
        catch
        {
            // Ignore transient script errors if window is closing.
        }
    }

    private string RenderPreviewFragment(string source, DocumentMode mode, string? baseDirectory) => mode switch
    {
        DocumentMode.LaTeX => LatexRenderer.RenderFragment(source, baseDirectory),
        DocumentMode.BibTeX => BibTeXRenderer.RenderFragment(source),
        DocumentMode.RestructuredText => RstRenderer.RenderFragment(source),
        DocumentMode.Mermaid => DiagramRenderer.RenderMermaidFragment(source),
        DocumentMode.Graphviz => DiagramRenderer.RenderGraphvizFragment(source),
        _ => _renderer.RenderFragment(source)
    };

    private async Task ApplyPreviewThemeAsync()
    {
        if (!_webViewReady || _previewWebView.CoreWebView2 is null || IsDisposed)
        {
            return;
        }

        try
        {
            _previewWebView.DefaultBackgroundColor = FluentTheme.Current.SurfacePrimary;
            string themeJson = MarkdownRenderer.BuildThemeJson(FluentTheme.Current);
            await _previewWebView.ExecuteScriptAsync($"window.applyFluentTheme({themeJson});");
        }
        catch
        {
            // Ignore if preview is shutting down.
        }
    }

    private async Task UpdatePreviewZoomAsync()
    {
        if (!_webViewReady || _previewWebView.CoreWebView2 is null || IsDisposed)
        {
            return;
        }

        double scale = Math.Round(_settings.EditorFontSize / 10.5, 3);
        try
        {
            await _previewWebView.ExecuteScriptAsync($"window.setPreviewFontScale({scale.ToString(System.Globalization.CultureInfo.InvariantCulture)});");
        }
        catch
        {
            // Ignore if preview is shutting down.
        }
    }

    private async Task SyncPreviewScrollAsync()
    {
        if (!SupportsLivePreview || !_webViewReady || _previewWebView.CoreWebView2 is null || IsDisposed)
        {
            return;
        }

        int topVisualLine = _editor.FirstVisibleLine;
        int charIndex = _editor.GetCharIndexForVisualLine(topVisualLine);
        int logicalLine = _minimap.GetLogicalLineForCharIndex(charIndex);
        try
        {
            await _previewWebView.ExecuteScriptAsync($"window.scrollToSourceLine({logicalLine});");
        }
        catch
        {
            // Ignore if preview is shutting down.
        }
    }

    private void Minimap_ScrollFractionRequested(object? sender, double fraction)
    {
        if (!_hasDocument)
        {
            return;
        }

        // Always update the active editor viewport immediately.
        if (_isLargeFileMode)
        {
            _largeEditor.ScrollToFraction(fraction);
        }
        else
        {
            _editor.ScrollToFraction(fraction);
        }

        _minimapCard.HeaderBadge = $"{(int)Math.Round(fraction * 100)}%";

        // Also update the rendered preview panel smoothly while dragging in Markdown/LaTeX mode.
        if (SupportsLivePreview && _settings.ViewMode != EditorViewMode.Editor)
        {
            if (_isLargeFileMode)
            {
                _scrollSyncTimer.Stop();
                _scrollSyncTimer.Interval = 90;
                _scrollSyncTimer.Start();
            }
            else
            {
                _pendingPreviewScrollFraction = fraction;
                if (!_previewScrollInFlight)
                {
                    _ = FlushPreviewFractionScrollAsync();
                }
            }
        }
    }

    private async Task FlushPreviewFractionScrollAsync()
    {
        if (_previewScrollInFlight || !_webViewReady || _previewWebView.CoreWebView2 is null || IsDisposed)
        {
            return;
        }

        _previewScrollInFlight = true;
        try
        {
            while (_pendingPreviewScrollFraction.HasValue && !IsDisposed && _webViewReady && _previewWebView.CoreWebView2 is not null)
            {
                double frac = _pendingPreviewScrollFraction.Value;
                _pendingPreviewScrollFraction = null;
                string fracStr = frac.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
                await _previewWebView.ExecuteScriptAsync($"window.scrollToFraction({fracStr});");
            }
        }
        catch
        {
            // Ignore if preview is shutting down.
        }
        finally
        {
            _previewScrollInFlight = false;
        }
    }

    private void UpdateMinimapViewportFromEditor()
    {
        if (!_hasDocument || _settings.ViewMode == EditorViewMode.Preview)
        {
            return;
        }

        if (_isLargeFileMode)
        {
            if (!_largeEditor.IsHandleCreated) return;
            _minimap.SetViewport(_largeEditor.FirstVisibleLine, _largeEditor.VisibleLineCount, _largeEditor.LineCount);
        }
        else
        {
            if (!_editor.IsHandleCreated) return;
            _minimap.SetViewport(_editor.FirstVisibleLine, _editor.GetVisibleLineCount(), _editor.VisualLineCount);
        }

        _minimapCard.HeaderBadge = $"{(int)Math.Round(_minimap.ScrollFraction * 100)}%";
    }

    private void SchedulePreviewAndStatsUpdate()
    {
        _renderTimer.Stop();
        _renderTimer.Interval = _documentMode switch
        {
            DocumentMode.Mermaid or DocumentMode.Graphviz => 200,
            DocumentMode.LaTeX => 130,
            _ => 85
        };
        _renderTimer.Start();
    }

    private void Editor_TextChanged(object? sender, EventArgs e)
    {
        if (_suppressTextChanged)
        {
            return;
        }

        // Fetch _editor.Text once per change to minimize Win32 WM_GETTEXT marshalling.
        string currentText = _editor.Text;
        _undoRedo.RecordChange(currentText, _editor.SelectionStart, _editor.SelectionLength);
        UpdateCaretStatus();
        SchedulePreviewAndStatsUpdate();
    }

    private void ApplyModeTransform(Func<string, int, int, EditResult> transform, string description)
    {
        if (!_hasDocument || !SupportsLivePreview)
        {
            return;
        }

        if (_isLargeFileMode)
        {
            _largeEditor.TransformSelection(transform, description);
            _largeEditor.Focus();
            return;
        }

        EditResult result = transform(_undoRedo.CurrentText, _editor.SelectionStart, _editor.SelectionLength);
        ApplyEditResult(result, description);
    }

    private void ApplyEditResult(EditResult result, string description)
    {
        if (string.Equals(result.Text, _undoRedo.CurrentText, StringComparison.Ordinal))
        {
            return;
        }

        _suppressTextChanged = true;
        try
        {
            _editor.Text = result.Text;
            _editor.SelectionStart = Math.Clamp(result.SelectionStart, 0, result.Text.Length);
            _editor.SelectionLength = Math.Clamp(result.SelectionLength, 0, result.Text.Length - _editor.SelectionStart);
            _editor.ScrollToCaret();
        }
        finally
        {
            _suppressTextChanged = false;
        }

        _undoRedo.RecordChange(
            result.Text,
            _editor.SelectionStart,
            _editor.SelectionLength,
            description,
            forceNewStep: true);

        UpdateCaretStatus();
        SchedulePreviewAndStatsUpdate();
        _editor.Focus();
    }

    private void PerformCut()
    {
        if (!_hasDocument) return;
        if (_isLargeFileMode) _largeEditor.Cut(); else _editor.Cut();
    }

    private void PerformCopy()
    {
        if (!_hasDocument) return;
        if (_isLargeFileMode) _largeEditor.Copy(); else _editor.Copy();
    }

    private void PerformSelectAll()
    {
        if (!_hasDocument) return;
        if (_isLargeFileMode) _largeEditor.SelectAll(); else _editor.SelectAll();
    }

    private void PasteFromClipboard()
    {
        if (!_hasDocument || !Clipboard.ContainsText())
        {
            return;
        }

        if (_isLargeFileMode)
        {
            _largeEditor.Paste();
            return;
        }

        string clip = NormalizeLineEndings(Clipboard.GetText());
        string current = _undoRedo.CurrentText;
        int start = Math.Clamp(_editor.SelectionStart, 0, current.Length);
        int len = Math.Clamp(_editor.SelectionLength, 0, current.Length - start);
        string updated = string.Concat(current.AsSpan(0, start), clip, current.AsSpan(start + len));
        ApplyEditResult(new EditResult(updated, start + clip.Length, 0), "Paste");
    }

    private void PerformUndo()
    {
        if (!_hasDocument)
        {
            return;
        }

        if (ActiveControl is TextBox tb && tb != _editor)
        {
            tb.Undo();
            return;
        }

        if (_isLargeFileMode)
        {
            _largeEditor.Undo();
            _largeEditor.Focus();
            return;
        }

        DocumentSnapshot? snapshot = _undoRedo.Undo();
        if (snapshot is not null)
        {
            RestoreSnapshot(snapshot);
        }
    }

    private void PerformRedo()
    {
        if (!_hasDocument)
        {
            return;
        }

        if (_isLargeFileMode)
        {
            _largeEditor.Redo();
            _largeEditor.Focus();
            return;
        }

        DocumentSnapshot? snapshot = _undoRedo.Redo();
        if (snapshot is not null)
        {
            RestoreSnapshot(snapshot);
        }
    }

    private void RestoreSnapshot(DocumentSnapshot snapshot)
    {
        _suppressTextChanged = true;
        try
        {
            _editor.Text = snapshot.Text;
            _editor.SelectionStart = Math.Clamp(snapshot.SelectionStart, 0, snapshot.Text.Length);
            _editor.SelectionLength = Math.Clamp(snapshot.SelectionLength, 0, snapshot.Text.Length - _editor.SelectionStart);
            _editor.ScrollToCaret();
        }
        finally
        {
            _suppressTextChanged = false;
        }

        UpdateCaretStatus();
        SchedulePreviewAndStatsUpdate();
        _editor.Focus();
    }

    private void UpdateHistoryAndTitleUi()
    {
        if (!_hasDocument)
        {
            _undoBtn.Enabled = false;
            _redoBtn.Enabled = false;
            _undoMenuItem.Enabled = false;
            _redoMenuItem.Enabled = false;
            _undoMenuItem.Text = "&Undo";
            _redoMenuItem.Text = "&Redo";
            Text = "TeXtmark";
            _statusFileLabel.Text = "No document loaded";
            _statusDot.Invalidate();
            return;
        }

        bool canUndo = _isLargeFileMode ? _largeEditor.UndoRedo.CanUndo : _undoRedo.CanUndo;
        bool canRedo = _isLargeFileMode ? _largeEditor.UndoRedo.CanRedo : _undoRedo.CanRedo;
        int undoCount = _isLargeFileMode ? _largeEditor.UndoRedo.UndoCount : _undoRedo.UndoCount;
        int redoCount = _isLargeFileMode ? _largeEditor.UndoRedo.RedoCount : _undoRedo.RedoCount;
        string? nextUndoDesc = _isLargeFileMode ? _largeEditor.UndoRedo.NextUndoDescription : _undoRedo.NextUndoDescription;
        string? nextRedoDesc = _isLargeFileMode ? _largeEditor.UndoRedo.NextRedoDescription : _undoRedo.NextRedoDescription;

        _undoBtn.Enabled = canUndo;
        _redoBtn.Enabled = canRedo;
        _undoMenuItem.Enabled = canUndo;
        _redoMenuItem.Enabled = canRedo;

        _undoMenuItem.Text = canUndo && nextUndoDesc is string uDesc
            ? $"&Undo {uDesc}"
            : "&Undo";
        _redoMenuItem.Text = canRedo && nextRedoDesc is string rDesc
            ? $"&Redo {rDesc}"
            : "&Redo";

        string undoTip = canUndo
            ? $"Undo {nextUndoDesc} (Ctrl+Z) • {undoCount} {(undoCount == 1 ? "step" : "steps")}"
            : "Undo (Ctrl+Z)";
        string redoTip = canRedo
            ? $"Redo {nextRedoDesc} (Ctrl+Y) • {redoCount} {(redoCount == 1 ? "step" : "steps")}"
            : "Redo (Ctrl+Y)";

        if (!string.Equals(undoTip, _lastUndoTip, StringComparison.Ordinal))
        {
            _lastUndoTip = undoTip;
            _toolTip.SetToolTip(_undoBtn, undoTip);
        }

        if (!string.Equals(redoTip, _lastRedoTip, StringComparison.Ordinal))
        {
            _lastRedoTip = redoTip;
            _toolTip.SetToolTip(_redoBtn, redoTip);
        }

        _statusHistoryLabel.Text = $"Undo: {undoCount} / Redo: {redoCount}";

        string defaultName = DefaultUntitledFileName;
        string fileName = string.IsNullOrEmpty(_currentFilePath)
            ? defaultName
            : Path.GetFileName(_currentFilePath);

        bool dirty = IsDocumentDirty;
        Text = dirty
            ? $"TeXtmark - ● {fileName}"
            : $"TeXtmark - {fileName}";

        _statusFileLabel.Text = dirty
            ? $"{fileName} • Unsaved changes"
            : string.IsNullOrEmpty(_currentFilePath)
                ? fileName
                : _currentFilePath;

        _statusDot.Invalidate();
    }

    private void UpdateCaretStatus()
    {
        (int line, int col) = _isLargeFileMode
            ? (_largeEditor.CaretLine, _largeEditor.CaretColumn)
            : _editor.GetCaretLineColumnFast();
        _statusCaretLabel.Text = $"Ln {line}, Col {col}";
    }

    private void UpdateDocumentStats(string text, long? exactFileSizeBytes = null)
    {
        (int words, int chars, int lines) = MarkdownEditHelper.GetDocumentStats(text);
        _statusStatsLabel.Text = $"{words:N0} words • {chars:N0} chars • {lines:N0} lines";

        long byteSize = exactFileSizeBytes
            ?? StreamingFileService.EstimateSerializedByteCount(text, _lineEnding, _currentEncoding);
        UpdateFileSizeStatus(byteSize);
    }

    private void UpdateFileSizeStatus(long bytes)
    {
        long clamped = Math.Max(0, bytes);
        _currentFileSizeBytes = clamped;

        if (clamped != _lastDisplayedFileSizeBytes)
        {
            _lastDisplayedFileSizeBytes = clamped;
            _statusFileSizeLabel.Text = StreamingFileService.FormatFileSize(clamped);
            _toolTip.SetToolTip(
                _statusFileSizeLabel,
                clamped == 1 ? "File size: 1 Byte" : $"File size: {clamped:N0} Bytes");
        }

        UpdateAtomicSaveIndicator();
    }

    private void UpdateAtomicSaveIndicator()
    {
        bool showAtomic = _hasDocument
            && (_isLargeFileMode || _currentFileSizeBytes >= StreamingFileService.LargeFileThresholdBytes);
        if (_statusAtomicSaveLabel.Visible != showAtomic)
        {
            _statusAtomicSaveLabel.Visible = showAtomic;
        }
    }

    private void UpdateLargeFileBannerText(long fileSizeBytes, int lineCount)
    {
        string suffix = SupportsLivePreview
            ? "Virtualized editor, atomic save & windowed preview active"
            : "Virtualized editor & atomic save active";
        _largeFileBannerLabel.Text =
            $"Large file mode ({StreamingFileService.FormatFileSize(fileSizeBytes)} • {lineCount:N0} lines) — {suffix}";
    }

    private async Task UpdateLargeDocumentStatsAsync()
    {
        if (!_hasDocument || !_isLargeFileMode || IsDisposed)
        {
            return;
        }

        int gen = ++_statsGeneration;
        LineEndingStyle lineEnding = _lineEnding;
        Encoding encoding = _currentEncoding;
        string[] snapshot = new string[_largeEditor.LineCount];
        IReadOnlyList<string> src = _largeEditor.Lines;
        for (int i = 0; i < src.Count; i++)
        {
            snapshot[i] = src[i];
        }

        (int words, int chars, int lines, long byteSize) = await Task.Run(() =>
        {
            int w = 0;
            int c = Math.Max(0, snapshot.Length - 1);
            long b = encoding.GetPreamble().Length;
            int newLineBytes = encoding.GetByteCount(lineEnding == LineEndingStyle.UnixLf ? "\n" : "\r\n");
            if (snapshot.Length > 1)
            {
                b += (long)(snapshot.Length - 1) * newLineBytes;
            }

            for (int i = 0; i < snapshot.Length; i++)
            {
                string line = snapshot[i];
                c += line.Length;
                b += encoding.GetByteCount(line);
                bool inWord = false;
                for (int j = 0; j < line.Length; j++)
                {
                    if (char.IsWhiteSpace(line[j])) inWord = false;
                    else if (!inWord) { inWord = true; w++; }
                }
            }

            return (w, c, snapshot.Length, b);
        });

        if (!IsDisposed && _isLargeFileMode && gen == _statsGeneration)
        {
            _statusStatsLabel.Text = $"{words:N0} words • {chars:N0} chars • {lines:N0} lines";
            UpdateFileSizeStatus(byteSize);
            UpdateLargeFileBannerText(byteSize, lines);
        }
    }

    private void FocusActiveEditor()
    {
        if (_isLargeFileMode)
        {
            _largeEditor.Focus();
        }
        else
        {
            _editor.Focus();
        }
    }

    #region File Operations

    private void SetNoDocumentState()
    {
        CancelPendingIo();
        _renderTimer.Stop();
        _scrollSyncTimer.Stop();
        _largeStatsTimer.Stop();
        _renderGeneration++;
        _statsGeneration++;
        _hasDocument = false;
        _hasPendingRender = false;
        _isLargeFileMode = false;
        _currentFileSizeBytes = 0;
        _lastDisplayedFileSizeBytes = -1;
        _currentFilePath = null;
        _currentEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        _lineEnding = LineEndingStyle.WindowsCrLf;
        _savedLineEnding = LineEndingStyle.WindowsCrLf;
        _findBar.Visible = false;
        _largeFileBanner.Visible = false;
        _largeEditor.Visible = false;
        _largeEditor.ClearDocument();
        _editorPaddingHost.Visible = true;
        _lastRenderedText = null;
        _lastRenderedBaseHref = null;
        _lastPreviewWindowStart = -1;
        _lastPreviewWindowEnd = -1;

        _suppressTextChanged = true;
        try
        {
            _editor.Text = string.Empty;
        }
        finally
        {
            _suppressTextChanged = false;
        }

        _undoRedo.Reset(string.Empty);
        _minimap.SetDocumentText(string.Empty);
        _minimap.ReleaseBitmapCache();

        ClearVirtualHostMapping();
        if (_webViewReady && _previewWebView.CoreWebView2 is not null)
        {
            _ = _previewWebView.ExecuteScriptAsync("window.clearPreviewContent?.();");
        }

        _splitContainer.Visible = false;
        _minimapHost.Visible = false;

        _saveMenuItem.Enabled = false;
        _saveAsMenuItem.Enabled = false;
        _closeDocMenuItem.Enabled = false;
        _exportMenuItem.Enabled = false;
        _editMenu.Enabled = false;
        _formatMenu.Enabled = false;
        _modeMenu.Enabled = false;
        _viewEditorMenuItem.Enabled = false;
        _viewSplitMenuItem.Enabled = false;
        _viewPreviewMenuItem.Enabled = false;
        _wordWrapMenuItem.Enabled = false;
        _syncScrollMenuItem.Enabled = false;
        _minimapMenuItem.Enabled = false;
        _viewModeControl.Visible = false;
        _wrapBtn.Enabled = false;
        _minimapBtn.Enabled = false;

        _statusCaretLabel.Visible = false;
        _statusStatsLabel.Visible = false;
        _statusFileSizeLabel.Visible = false;
        _statusAtomicSaveLabel.Visible = false;
        _statusHistoryLabel.Visible = false;
        _statusModeLabel.Visible = false;
        _statusLineEndingLabel.Visible = false;
        _statusZoomLabel.Visible = false;

        UpdateHistoryAndTitleUi();
    }

    private void EnsureDocumentOpenUi()
    {
        if (_hasDocument)
        {
            return;
        }

        _hasDocument = true;
        _splitContainer.Visible = true;
        _minimapHost.Visible = _settings.ShowMinimap;
        _workspaceHost.PerformLayout();

        _saveMenuItem.Enabled = true;
        _saveAsMenuItem.Enabled = true;
        _closeDocMenuItem.Enabled = true;
        _exportMenuItem.Enabled = true;
        _editMenu.Enabled = true;
        _modeMenu.Enabled = true;
        _wordWrapMenuItem.Enabled = !_isLargeFileMode;
        _minimapMenuItem.Enabled = true;
        _wrapBtn.Enabled = !_isLargeFileMode;
        _minimapBtn.Enabled = true;

        _statusCaretLabel.Visible = true;
        _statusStatsLabel.Visible = true;
        _statusFileSizeLabel.Visible = true;
        UpdateAtomicSaveIndicator();
        _statusHistoryLabel.Visible = true;
        _statusModeLabel.Visible = true;
        _statusLineEndingLabel.Visible = true;
        _statusZoomLabel.Visible = true;
    }

    private void SetEditorEngineMode(bool largeFileMode, long fileSizeBytes = 0, int lineCount = 0)
    {
        _isLargeFileMode = largeFileMode;
        _largeEditor.Visible = largeFileMode;
        _editorPaddingHost.Visible = !largeFileMode;
        _largeFileBanner.Visible = largeFileMode;

        if (largeFileMode)
        {
            UpdateLargeFileBannerText(fileSizeBytes, lineCount);
            _editorCard.HeaderBadge = "UTF-8 • Large File";
        }
        else
        {
            _largeEditor.ClearDocument();
            _editorCard.HeaderBadge = _settings.WordWrap ? "UTF-8 • Wrap" : "UTF-8 • No Wrap";
        }

        _wordWrapMenuItem.Enabled = _hasDocument && !largeFileMode;
        _wrapBtn.Enabled = _hasDocument && !largeFileMode;
        UpdateAtomicSaveIndicator();
    }

    private async Task CloseDocumentAsync()
    {
        if (!_hasDocument || !await ConfirmDiscardChangesAsync())
        {
            return;
        }

        SetNoDocumentState();
    }

    private async Task NewDocumentAsync(DocumentMode mode)
    {
        if (_isIoBusy || !await ConfirmDiscardChangesAsync())
        {
            return;
        }

        _currentFilePath = null;
        _currentEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        _lineEnding = LineEndingStyle.WindowsCrLf;
        _savedLineEnding = LineEndingStyle.WindowsCrLf;
        EnsureDocumentOpenUi();
        SetEditorEngineMode(largeFileMode: false);
        ApplyDocumentMode(mode);
        UpdateLineEndingUi();
        LoadTextIntoEditor(string.Empty);
        FocusActiveEditor();
    }

    private async Task OpenDocumentAsync()
    {
        if (_isIoBusy || !await ConfirmDiscardChangesAsync())
        {
            return;
        }

        using var dialog = new OpenFileDialog
        {
            Title = "Open Document",
            Filter = "All Supported Files (*.md;*.markdown;*.mdown;*.tex;*.ltx;*.latex;*.bib;*.rst;*.rest;*.mmd;*.mermaid;*.dot;*.gv;*.txt)|*.md;*.markdown;*.mdown;*.tex;*.ltx;*.latex;*.bib;*.rst;*.rest;*.mmd;*.mermaid;*.dot;*.gv;*.txt|Markdown Files (*.md;*.markdown;*.mdown)|*.md;*.markdown;*.mdown|LaTeX Files (*.tex;*.ltx;*.latex)|*.tex;*.ltx;*.latex|BibTeX Files (*.bib)|*.bib|reStructuredText Files (*.rst;*.rest)|*.rst;*.rest|Mermaid Diagrams (*.mmd;*.mermaid)|*.mmd;*.mermaid|Graphviz Diagrams (*.dot;*.gv)|*.dot;*.gv|Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            CheckFileExists = true
        };

        if (!string.IsNullOrEmpty(_currentFilePath))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(_currentFilePath);
        }

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            await LoadFileFromPathAsync(dialog.FileName);
        }
    }

    private Task<bool> SaveDocumentAsync()
    {
        if (!_hasDocument || _isIoBusy)
        {
            return Task.FromResult(false);
        }

        if (string.IsNullOrEmpty(_currentFilePath))
        {
            return SaveDocumentAsAsync();
        }

        return WriteDocumentToPathAsync(_currentFilePath);
    }

    private Task<bool> SaveDocumentAsAsync()
    {
        if (!_hasDocument || _isIoBusy)
        {
            return Task.FromResult(false);
        }

        string defaultName = DefaultUntitledFileName;
        (string filter, string defaultExt) = _documentMode switch
        {
            DocumentMode.PlainText => ("Text File (*.txt)|*.txt|Markdown File (*.md)|*.md|LaTeX File (*.tex)|*.tex|All Files (*.*)|*.*", "txt"),
            DocumentMode.LaTeX => ("LaTeX File (*.tex)|*.tex|BibTeX File (*.bib)|*.bib|Markdown File (*.md)|*.md|All Files (*.*)|*.*", "tex"),
            DocumentMode.BibTeX => ("BibTeX File (*.bib)|*.bib|LaTeX File (*.tex)|*.tex|All Files (*.*)|*.*", "bib"),
            DocumentMode.RestructuredText => ("reStructuredText File (*.rst)|*.rst|Markdown File (*.md)|*.md|All Files (*.*)|*.*", "rst"),
            DocumentMode.Mermaid => ("Mermaid Diagram (*.mmd)|*.mmd|Mermaid File (*.mermaid)|*.mermaid|All Files (*.*)|*.*", "mmd"),
            DocumentMode.Graphviz => ("Graphviz DOT File (*.dot)|*.dot|Graphviz File (*.gv)|*.gv|All Files (*.*)|*.*", "dot"),
            _ => ("Markdown File (*.md)|*.md|LaTeX File (*.tex)|*.tex|BibTeX File (*.bib)|*.bib|reStructuredText File (*.rst)|*.rst|Mermaid Diagram (*.mmd)|*.mmd|Graphviz File (*.dot)|*.dot|Text File (*.txt)|*.txt|All Files (*.*)|*.*", "md")
        };

        using var dialog = new SaveFileDialog
        {
            Title = "Save Document",
            Filter = filter,
            DefaultExt = defaultExt,
            AddExtension = true,
            FileName = string.IsNullOrEmpty(_currentFilePath) ? defaultName : Path.GetFileName(_currentFilePath)
        };

        if (!string.IsNullOrEmpty(_currentFilePath))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(_currentFilePath);
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return Task.FromResult(false);
        }

        return WriteDocumentToPathAsync(dialog.FileName);
    }

    private void ExportDocument()
    {
        if (!_hasDocument)
        {
            return;
        }

        if (_isLargeFileMode)
        {
            MessageBox.Show(this,
                "Export is disabled for very large files (> 1 MB) to avoid excessive memory usage.",
                "Export Document",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        string baseName = Path.GetFileNameWithoutExtension(
            string.IsNullOrEmpty(_currentFilePath) ? DefaultUntitledFileName : _currentFilePath);

        using var dialog = new SaveFileDialog
        {
            Title = "Export Document",
            Filter = "Word Document (*.docx)|*.docx|Rich Text Format (*.rtf)|*.rtf|HTML Document (*.html)|*.html",
            DefaultExt = "docx",
            AddExtension = true,
            FileName = baseName
        };

        if (!string.IsNullOrEmpty(_currentFilePath))
        {
            dialog.InitialDirectory = Path.GetDirectoryName(_currentFilePath);
        }

        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            UseWaitCursor = true;
            string? baseDir = !string.IsNullOrEmpty(_currentFilePath)
                ? Path.GetDirectoryName(_currentFilePath)
                : null;
            string ext = Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if (string.IsNullOrEmpty(ext))
            {
                ext = dialog.FilterIndex switch
                {
                    2 => ".rtf",
                    3 => ".html",
                    _ => ".docx"
                };
            }

            switch (ext)
            {
                case ".rtf":
                    DocumentExporter.ExportToRtf(dialog.FileName, _undoRedo.CurrentText, _documentMode, _renderer, baseDir);
                    break;
                case ".html":
                case ".htm":
                {
                    string html = _renderer.BuildStandaloneHtml(_undoRedo.CurrentText, baseName, FluentTheme.Current, mode: _documentMode, baseDirectory: baseDir);
                    File.WriteAllText(dialog.FileName, html, new UTF8Encoding(false));
                    break;
                }
                default:
                    DocumentExporter.ExportToDocx(dialog.FileName, _undoRedo.CurrentText, _documentMode, _renderer, baseDir);
                    break;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not export document:\n{ex.Message}", "Export Failed",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    public async Task LoadFileFromPathAsync(string path)
    {
        CancelPendingIo();
        _ioCts = new CancellationTokenSource();
        CancellationToken ct = _ioCts.Token;

        SetIoBusy(true, $"Opening {Path.GetFileName(path)}...");
        try
        {
            LoadedDocument loaded = await StreamingFileService.LoadFileAsync(path, ct);
            if (IsDisposed || ct.IsCancellationRequested)
            {
                return;
            }

            _currentEncoding = loaded.Encoding;
            _currentFilePath = loaded.FilePath;
            _lineEnding = loaded.LineEnding;
            _savedLineEnding = loaded.LineEnding;

            EnsureDocumentOpenUi();

            if (loaded.IsLargeFile && loaded.Lines is not null)
            {
                _suppressTextChanged = true;
                try { _editor.Text = string.Empty; }
                finally { _suppressTextChanged = false; }
                _undoRedo.Reset(string.Empty);

                SetEditorEngineMode(largeFileMode: true, loaded.FileSizeBytes, loaded.LineCount);
                ApplyDocumentMode(loaded.Mode);
                _largeEditor.LoadLines(loaded.Lines);
                _largeContentVersion++;
                _lastPreviewWindowStart = -1;
                _lastPreviewWindowEnd = -1;
                _minimap.SetDocumentLines(_largeEditor.Lines);
                _statusStatsLabel.Text = $"{loaded.WordCount:N0} words • {loaded.CharCount:N0} chars • {loaded.LineCount:N0} lines";
                UpdateFileSizeStatus(loaded.FileSizeBytes);
                UpdateLargeFileBannerText(loaded.FileSizeBytes, loaded.LineCount);
                UpdateCaretStatus();
                UpdateMinimapViewportFromEditor();
                UpdateLineEndingUi();
                UpdateHistoryAndTitleUi();
                _ = UpdatePreviewContentAsync();
            }
            else
            {
                SetEditorEngineMode(largeFileMode: false);
                ApplyDocumentMode(loaded.Mode);
                UpdateLineEndingUi();
                LoadTextIntoEditor(loaded.Text ?? string.Empty, loaded.FileSizeBytes);
            }

            _settings.AddRecentFile(path);
            RebuildRecentFilesMenu();
            FocusActiveEditor();
        }
        catch (OperationCanceledException)
        {
            // Cancelled by a newer file operation.
        }
        catch (OutOfMemoryException)
        {
            GC.Collect();
            MessageBox.Show(this,
                $"Not enough available memory to open \"{Path.GetFileName(path)}\".",
                "Open Failed",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open \"{path}\":\n{ex.Message}", "Open Failed",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            SetIoBusy(false);
        }
    }

    public async Task<bool> WriteDocumentToPathAsync(string path)
    {
        if (!_hasDocument)
        {
            return false;
        }

        SetIoBusy(true, $"Saving {Path.GetFileName(path)}...");
        try
        {
            long bytesWritten;
            if (_isLargeFileMode)
            {
                bytesWritten = await StreamingFileService.SaveLinesAtomicAsync(path, _largeEditor.Lines, _lineEnding, _currentEncoding);
                _largeEditor.UndoRedo.MarkSaved();
            }
            else
            {
                bytesWritten = await StreamingFileService.SaveTextAtomicAsync(path, _undoRedo.CurrentText, _lineEnding, _currentEncoding);
                _undoRedo.MarkSaved();
            }

            if (IsDisposed)
            {
                return true;
            }

            _currentFilePath = path;
            _savedLineEnding = _lineEnding;
            UpdateFileSizeStatus(bytesWritten);
            if (_isLargeFileMode)
            {
                UpdateLargeFileBannerText(bytesWritten, _largeEditor.LineCount);
            }

            DocumentMode detectedMode = LineEndingHelper.DetectDocumentMode(path);
            if (detectedMode != _documentMode)
            {
                ApplyDocumentMode(detectedMode);
            }

            _settings.AddRecentFile(path);
            RebuildRecentFilesMenu();
            UpdateVirtualHostMapping();
            UpdateHistoryAndTitleUi();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not save \"{path}\":\n{ex.Message}", "Save Failed",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            SetIoBusy(false);
        }
    }

    private void SetIoBusy(bool busy, string? statusMessage = null)
    {
        if (IsDisposed)
        {
            return;
        }

        _isIoBusy = busy;
        UseWaitCursor = busy;
        if (busy && !string.IsNullOrEmpty(statusMessage))
        {
            _statusFileLabel.Text = statusMessage;
        }
        else if (!busy)
        {
            UpdateHistoryAndTitleUi();
        }
    }

    private void CancelPendingIo()
    {
        if (_ioCts is not null)
        {
            try { _ioCts.Cancel(); } catch { }
            _ioCts.Dispose();
            _ioCts = null;
        }
    }

    private void LoadTextIntoEditor(string normalizedText, long? exactFileSizeBytes = null)
    {
        _suppressTextChanged = true;
        try
        {
            _editor.Text = normalizedText;
            _editor.SelectionStart = 0;
            _editor.SelectionLength = 0;
        }
        finally
        {
            _suppressTextChanged = false;
        }

        _lastRenderedText = null;
        _undoRedo.Reset(normalizedText);
        _minimap.SetDocumentText(normalizedText);
        UpdateDocumentStats(normalizedText, exactFileSizeBytes);
        UpdateCaretStatus();
        UpdateMinimapViewportFromEditor();
        UpdateHistoryAndTitleUi();
        _ = UpdatePreviewContentAsync();
    }

    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!IsDocumentDirty)
        {
            return true;
        }

        string defaultName = DefaultUntitledFileName;
        string fileName = string.IsNullOrEmpty(_currentFilePath)
            ? defaultName
            : Path.GetFileName(_currentFilePath);

        DialogResult choice = MessageBox.Show(
            this,
            $"Do you want to save changes to \"{fileName}\"?",
            "TeXtmark — Unsaved Changes",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button1);

        return choice switch
        {
            DialogResult.Yes => await SaveDocumentAsync(),
            DialogResult.No => true,
            _ => false
        };
    }

    private void ClearVirtualHostMapping()
    {
        if (_previewWebView.CoreWebView2 is null || string.IsNullOrEmpty(_mappedAssetDirectory))
        {
            _mappedAssetDirectory = null;
            return;
        }

        try
        {
            _previewWebView.CoreWebView2.ClearVirtualHostNameToFolderMapping(LocalAssetsHost);
        }
        catch
        {
            // Ignore cleanup errors during shutdown.
        }
        finally
        {
            _mappedAssetDirectory = null;
        }
    }

    private void RebuildRecentFilesMenu()
    {
        // Dispose removed ToolStripItems to avoid leaking handles and event handler closures.
        for (int i = _recentFilesMenu.DropDownItems.Count - 1; i >= 0; i--)
        {
            ToolStripItem oldItem = _recentFilesMenu.DropDownItems[i];
            _recentFilesMenu.DropDownItems.RemoveAt(i);
            oldItem.Dispose();
        }

        // Avoid synchronous File.Exists disk/network probes at startup; prune missing files on click.
        if (_settings.RecentFiles.Count == 0)
        {
            var emptyItem = new ToolStripMenuItem("(No recent files)") { Enabled = false };
            _recentFilesMenu.DropDownItems.Add(emptyItem);
            return;
        }

        foreach (string path in _settings.RecentFiles)
        {
            var item = new ToolStripMenuItem(path);
            item.Click += async (_, _) =>
            {
                if (_isIoBusy)
                {
                    return;
                }

                if (!File.Exists(path))
                {
                    _settings.RecentFiles.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
                    _settings.Save();
                    RebuildRecentFilesMenu();
                    MessageBox.Show(this, $"The file \"{path}\" could not be found and was removed from Recent Files.",
                        "File Not Found", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                if (await ConfirmDiscardChangesAsync())
                {
                    await LoadFileFromPathAsync(path);
                }
            };
            _recentFilesMenu.DropDownItems.Add(item);
        }

        _recentFilesMenu.DropDownItems.Add(new ToolStripSeparator());
        var clearItem = new ToolStripMenuItem("Clear Recent Files");
        clearItem.Click += (_, _) =>
        {
            _settings.RecentFiles.Clear();
            _settings.Save();
            RebuildRecentFilesMenu();
        };
        _recentFilesMenu.DropDownItems.Add(clearItem);
    }

    private void Form1_FormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_bypassClosePrompt || !IsDocumentDirty)
        {
            _settings.Save();
            return;
        }

        string defaultName = DefaultUntitledFileName;
        string fileName = string.IsNullOrEmpty(_currentFilePath)
            ? defaultName
            : Path.GetFileName(_currentFilePath);

        DialogResult choice = MessageBox.Show(
            this,
            $"Do you want to save changes to \"{fileName}\"?",
            "TeXtmark — Unsaved Changes",
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Question,
            MessageBoxDefaultButton.Button1);

        if (choice == DialogResult.Cancel)
        {
            e.Cancel = true;
            return;
        }

        if (choice == DialogResult.Yes)
        {
            e.Cancel = true;
            _ = SaveAndCloseAsync();
            return;
        }

        _settings.Save();
    }

    private async Task SaveAndCloseAsync()
    {
        if (await SaveDocumentAsync() && !IsDisposed)
        {
            _bypassClosePrompt = true;
            Close();
        }
    }

    private void Form1_DragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            e.Effect = DragDropEffects.Copy;
        }
    }

    private async void Form1_DragDrop(object? sender, DragEventArgs e)
    {
        if (!_isIoBusy && e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0 && File.Exists(files[0]))
        {
            if (await ConfirmDiscardChangesAsync())
            {
                await LoadFileFromPathAsync(files[0]);
            }
        }
    }

    #endregion

    #region View, Theme, Find/Replace

    private void ApplyDocumentMode(DocumentMode mode)
    {
        _documentMode = mode;
        bool isMarkdown = mode == DocumentMode.Markdown;
        bool isLatex = mode == DocumentMode.LaTeX;
        bool isBibTeX = mode == DocumentMode.BibTeX;
        bool isRst = mode == DocumentMode.RestructuredText;
        bool isMermaid = mode == DocumentMode.Mermaid;
        bool isGraphviz = mode == DocumentMode.Graphviz;
        bool supportsPreview = mode != DocumentMode.PlainText;

        _editorCard.HeaderTitle = mode switch
        {
            DocumentMode.LaTeX => "LATEX",
            DocumentMode.BibTeX => "BIBTEX",
            DocumentMode.RestructuredText => "RESTRUCTUREDTEXT",
            DocumentMode.Mermaid => "MERMAID",
            DocumentMode.Graphviz => "GRAPHVIZ",
            DocumentMode.PlainText => "PLAIN TEXT",
            _ => "MARKDOWN"
        };
        _editor.SmartMarkdownEnter = isMarkdown;
        _largeEditor.SmartMarkdownEnter = isMarkdown;
        _minimap.PlainTextMode = !isMarkdown;

        _formatMenu.Enabled = supportsPreview;
        RebuildFormatMenu();
        _exportMenuItem.Enabled = _hasDocument;
        _viewEditorMenuItem.Enabled = supportsPreview;
        _viewSplitMenuItem.Enabled = supportsPreview;
        _viewPreviewMenuItem.Enabled = supportsPreview;
        _syncScrollMenuItem.Enabled = supportsPreview;
        _viewModeControl.Visible = supportsPreview;

        _modeMarkdownMenuItem.Checked = isMarkdown;
        _modeLatexMenuItem.Checked = isLatex;
        _modeBibTeXMenuItem.Checked = isBibTeX;
        _modeRstMenuItem.Checked = isRst;
        _modeMermaidMenuItem.Checked = isMermaid;
        _modeGraphvizMenuItem.Checked = isGraphviz;
        _modePlainTextMenuItem.Checked = mode == DocumentMode.PlainText;
        _statusModeLabel.Text = mode switch
        {
            DocumentMode.LaTeX => "LaTeX",
            DocumentMode.BibTeX => "BibTeX",
            DocumentMode.RestructuredText => "reStructuredText",
            DocumentMode.Mermaid => "Mermaid",
            DocumentMode.Graphviz => "Graphviz",
            DocumentMode.PlainText => "Plain Text",
            _ => "Markdown"
        };

        // Force preview re-render when switching between Markdown and LaTeX.
        _lastRenderedText = null;
        _lastPreviewWindowStart = -1;
        _lastPreviewWindowEnd = -1;

        if (supportsPreview)
        {
            SetViewMode(_settings.ViewMode, save: false);
        }
        else
        {
            _splitContainer.Panel1Collapsed = false;
            _splitContainer.Panel2Collapsed = true;
            FocusActiveEditor();
        }

        if (_isLargeFileMode)
        {
            UpdateLargeFileBannerText(_currentFileSizeBytes, _largeEditor.LineCount);
        }

        UpdateLineEndingUi();
        UpdateHistoryAndTitleUi();
    }

    private void RebuildFormatMenu()
    {
        for (int i = _formatMenu.DropDownItems.Count - 1; i >= 0; i--)
        {
            ToolStripItem oldItem = _formatMenu.DropDownItems[i];
            _formatMenu.DropDownItems.RemoveAt(i);
            oldItem.Dispose();
        }

        ToolStripMenuItem MakeItem(string text, Func<string, int, int, EditResult> transform, string description, Keys shortcut = Keys.None)
        {
            var item = new ToolStripMenuItem(text, null, (_, _) => ApplyModeTransform(transform, description));
            if (shortcut != Keys.None)
            {
                item.ShortcutKeys = shortcut;
            }

            return item;
        }

        switch (_documentMode)
        {
            case DocumentMode.Markdown:
                _formatMenu.DropDownItems.AddRange([
                    MakeItem("Heading &1", (t, s, l) => MarkdownEditHelper.ToggleHeading(t, s, l, 1), "Heading 1", Keys.Control | Keys.D1),
                    MakeItem("Heading &2", (t, s, l) => MarkdownEditHelper.ToggleHeading(t, s, l, 2), "Heading 2", Keys.Control | Keys.D2),
                    MakeItem("Heading &3", (t, s, l) => MarkdownEditHelper.ToggleHeading(t, s, l, 3), "Heading 3", Keys.Control | Keys.D3),
                    new ToolStripSeparator(),
                    MakeItem("&Bold", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, "**", "**", "bold text"), "Bold", Keys.Control | Keys.B),
                    MakeItem("&Italic", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, "*", "*", "italic text"), "Italic", Keys.Control | Keys.I),
                    MakeItem("&Strikethrough", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, "~~", "~~", "strikethrough"), "Strikethrough"),
                    MakeItem("Inline &Code", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, "`", "`", "code"), "Inline code", Keys.Control | Keys.E),
                    MakeItem("Code &Block", MarkdownEditHelper.InsertCodeBlock, "Code block"),
                    new ToolStripSeparator(),
                    MakeItem("&Blockquote", (t, s, l) => MarkdownEditHelper.ToggleLinePrefix(t, s, l, "> "), "Blockquote"),
                    MakeItem("B&ullet List", (t, s, l) => MarkdownEditHelper.ToggleLinePrefix(t, s, l, "- "), "Bullet list"),
                    MakeItem("&Numbered List", MarkdownEditHelper.ToggleNumberedList, "Numbered list"),
                    MakeItem("&Task List", (t, s, l) => MarkdownEditHelper.ToggleLinePrefix(t, s, l, "- [ ] "), "Task list"),
                    new ToolStripSeparator(),
                    MakeItem("Insert &Link", MarkdownEditHelper.InsertLink, "Insert link", Keys.Control | Keys.K),
                    MakeItem("Insert T&able", MarkdownEditHelper.InsertTable, "Insert table"),
                    MakeItem("&Horizontal Rule", MarkdownEditHelper.InsertHorizontalRule, "Horizontal rule"),
                    new ToolStripSeparator(),
                    MakeItem("Inline &Math ($...$)", MarkdownEditHelper.InsertInlineMath, "Inline math", Keys.Control | Keys.Shift | Keys.M),
                    MakeItem("Math &Block ($$...$$)", MarkdownEditHelper.InsertMathBlock, "Math block", Keys.Control | Keys.Alt | Keys.M)
                ]);
                break;

            case DocumentMode.LaTeX:
                _formatMenu.DropDownItems.AddRange([
                    MakeItem("&Section", (t, s, l) => LatexEditHelper.InsertSection(t, s, l, 1), "Section", Keys.Control | Keys.D1),
                    MakeItem("S&ubsection", (t, s, l) => LatexEditHelper.InsertSection(t, s, l, 2), "Subsection", Keys.Control | Keys.D2),
                    MakeItem("Subsu&bsection", (t, s, l) => LatexEditHelper.InsertSection(t, s, l, 3), "Subsubsection", Keys.Control | Keys.D3),
                    new ToolStripSeparator(),
                    MakeItem("&Bold (\\textbf)", (t, s, l) => LatexEditHelper.WrapCommand(t, s, l, "textbf", "bold text"), "Bold", Keys.Control | Keys.B),
                    MakeItem("&Italic (\\textit)", (t, s, l) => LatexEditHelper.WrapCommand(t, s, l, "textit", "italic text"), "Italic", Keys.Control | Keys.I),
                    MakeItem("Strikethrou&gh (\\sout)", (t, s, l) => LatexEditHelper.WrapCommand(t, s, l, "sout", "strikethrough"), "Strikethrough"),
                    MakeItem("Monospace (\\t&exttt)", (t, s, l) => LatexEditHelper.WrapCommand(t, s, l, "texttt", "code"), "Monospace", Keys.Control | Keys.E),
                    MakeItem("&Verbatim Block", (t, s, l) => LatexEditHelper.InsertEnvironment(t, s, l, "verbatim", "code"), "Verbatim block"),
                    new ToolStripSeparator(),
                    MakeItem("&Quote Environment", (t, s, l) => LatexEditHelper.InsertEnvironment(t, s, l, "quote", "Quoted text"), "Quote environment"),
                    MakeItem("Itemize &List", (t, s, l) => LatexEditHelper.InsertListEnvironment(t, s, l, "itemize"), "Itemize list"),
                    MakeItem("&Enumerate List", (t, s, l) => LatexEditHelper.InsertListEnvironment(t, s, l, "enumerate"), "Enumerate list"),
                    new ToolStripSeparator(),
                    MakeItem("Insert &Link (\\href)", LatexEditHelper.InsertLink, "Insert link", Keys.Control | Keys.K),
                    MakeItem("Insert T&abular", LatexEditHelper.InsertTable, "Insert tabular"),
                    MakeItem("&Horizontal Rule (\\hrule)", LatexEditHelper.InsertHorizontalRule, "Horizontal rule"),
                    new ToolStripSeparator(),
                    MakeItem("Inline &Math ($...$)", MarkdownEditHelper.InsertInlineMath, "Inline math", Keys.Control | Keys.Shift | Keys.M),
                    MakeItem("E&quation Environment", LatexEditHelper.InsertEquation, "Equation environment", Keys.Control | Keys.Alt | Keys.M),
                    new ToolStripSeparator(),
                    MakeItem("Insert LaTeX Article &Template", LatexEditHelper.InsertArticleTemplate, "Insert LaTeX article template")
                ]);
                break;

            case DocumentMode.RestructuredText:
                _formatMenu.DropDownItems.AddRange([
                    MakeItem("Heading &1 (===)", (t, s, l) => RstEditHelper.InsertHeading(t, s, l, 1), "Heading 1", Keys.Control | Keys.D1),
                    MakeItem("Heading &2 (---)", (t, s, l) => RstEditHelper.InsertHeading(t, s, l, 2), "Heading 2", Keys.Control | Keys.D2),
                    MakeItem("Heading &3 (~~~)", (t, s, l) => RstEditHelper.InsertHeading(t, s, l, 3), "Heading 3", Keys.Control | Keys.D3),
                    new ToolStripSeparator(),
                    MakeItem("&Bold", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, "**", "**", "bold text"), "Bold", Keys.Control | Keys.B),
                    MakeItem("&Italic", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, "*", "*", "italic text"), "Italic", Keys.Control | Keys.I),
                    MakeItem("Inline &Literal (``...``)", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, "``", "``", "code"), "Inline literal", Keys.Control | Keys.E),
                    MakeItem("Code &Block (.. code-block::)", RstEditHelper.InsertCodeBlock, "Code block"),
                    new ToolStripSeparator(),
                    MakeItem("&Blockquote", (t, s, l) => MarkdownEditHelper.ToggleLinePrefix(t, s, l, "   "), "Blockquote"),
                    MakeItem("B&ullet List", (t, s, l) => MarkdownEditHelper.ToggleLinePrefix(t, s, l, "- "), "Bullet list"),
                    MakeItem("&Numbered List", MarkdownEditHelper.ToggleNumberedList, "Numbered list"),
                    new ToolStripSeparator(),
                    MakeItem("Insert &Link", RstEditHelper.InsertLink, "Insert link", Keys.Control | Keys.K),
                    MakeItem("Insert List-T&able", RstEditHelper.InsertTable, "Insert list-table"),
                    MakeItem("&Horizontal Transition (----)", RstEditHelper.InsertHorizontalRule, "Horizontal transition"),
                    MakeItem("Insert &Note Admonition", (t, s, l) => RstEditHelper.InsertAdmonition(t, s, l, "note"), "Insert note admonition"),
                    new ToolStripSeparator(),
                    MakeItem("Inline &Math (:math:)", (t, s, l) => MarkdownEditHelper.WrapSelection(t, s, l, ":math:`", "`", "E = mc^2"), "Inline math", Keys.Control | Keys.Shift | Keys.M),
                    MakeItem("Math &Block (.. math::)", RstEditHelper.InsertMathBlock, "Math block", Keys.Control | Keys.Alt | Keys.M),
                    new ToolStripSeparator(),
                    MakeItem("Insert reStructuredText &Template", RstEditHelper.InsertRstTemplate, "Insert reStructuredText template")
                ]);
                break;

            case DocumentMode.BibTeX:
                _formatMenu.DropDownItems.AddRange([
                    MakeItem("Insert @&article Entry", (t, s, l) => RstEditHelper.InsertBibTeXEntry(t, s, l, "article"), "Insert @article"),
                    MakeItem("Insert @&book Entry", (t, s, l) => RstEditHelper.InsertBibTeXEntry(t, s, l, "book"), "Insert @book"),
                    MakeItem("Insert @&inproceedings Entry", (t, s, l) => RstEditHelper.InsertBibTeXEntry(t, s, l, "inproceedings"), "Insert @inproceedings"),
                    MakeItem("Insert @&misc Entry", (t, s, l) => RstEditHelper.InsertBibTeXEntry(t, s, l, "misc"), "Insert @misc")
                ]);
                break;

            case DocumentMode.Mermaid:
                _formatMenu.DropDownItems.AddRange([
                    MakeItem("Insert &Flowchart Template", (t, s, l) => RstEditHelper.InsertMermaidTemplate(t, s, l, "flowchart"), "Insert flowchart"),
                    MakeItem("Insert &Sequence Diagram Template", (t, s, l) => RstEditHelper.InsertMermaidTemplate(t, s, l, "sequence"), "Insert sequence diagram"),
                    MakeItem("Insert &Class Diagram Template", (t, s, l) => RstEditHelper.InsertMermaidTemplate(t, s, l, "class"), "Insert class diagram"),
                    MakeItem("Insert S&tate Diagram Template", (t, s, l) => RstEditHelper.InsertMermaidTemplate(t, s, l, "state"), "Insert state diagram"),
                    MakeItem("Insert &ER Diagram Template", (t, s, l) => RstEditHelper.InsertMermaidTemplate(t, s, l, "er"), "Insert ER diagram")
                ]);
                break;

            case DocumentMode.Graphviz:
                _formatMenu.DropDownItems.AddRange([
                    MakeItem("Insert &Directed Graph (digraph)", (t, s, l) => RstEditHelper.InsertGraphvizTemplate(t, s, l, "digraph"), "Insert digraph"),
                    MakeItem("Insert &Undirected Graph (graph)", (t, s, l) => RstEditHelper.InsertGraphvizTemplate(t, s, l, "graph"), "Insert graph"),
                    MakeItem("Insert &Subgraph Cluster", (t, s, l) => RstEditHelper.InsertGraphvizTemplate(t, s, l, "cluster"), "Insert subgraph cluster")
                ]);
                break;
        }
    }

    private void SetLineEndingStyle(LineEndingStyle style)
    {
        if (_lineEnding == style)
        {
            return;
        }

        _lineEnding = style;
        UpdateLineEndingUi();
        UpdateHistoryAndTitleUi();

        if (_hasDocument)
        {
            if (_isLargeFileMode)
            {
                _ = UpdateLargeDocumentStatsAsync();
            }
            else
            {
                UpdateFileSizeStatus(
                    StreamingFileService.EstimateSerializedByteCount(_undoRedo.CurrentText, _lineEnding, _currentEncoding));
            }
        }
    }

    private void UpdateLineEndingUi()
    {
        _crlfMenuItem.Checked = _lineEnding == LineEndingStyle.WindowsCrLf;
        _lfMenuItem.Checked = _lineEnding == LineEndingStyle.UnixLf;
        _statusLineEndingLabel.Text = LineEndingHelper.GetDisplayLabel(_lineEnding);

        if (_lineEndingContextMenu.Items[0] is ToolStripMenuItem crlfItem)
        {
            crlfItem.Checked = _lineEnding == LineEndingStyle.WindowsCrLf;
        }

        if (_lineEndingContextMenu.Items[1] is ToolStripMenuItem lfItem)
        {
            lfItem.Checked = _lineEnding == LineEndingStyle.UnixLf;
        }

        DocumentMode[] contextModes =
        [
            DocumentMode.Markdown,
            DocumentMode.LaTeX,
            DocumentMode.BibTeX,
            DocumentMode.RestructuredText,
            DocumentMode.Mermaid,
            DocumentMode.Graphviz,
            DocumentMode.PlainText
        ];
        for (int i = 0; i < contextModes.Length && i < _modeContextMenu.Items.Count; i++)
        {
            if (_modeContextMenu.Items[i] is ToolStripMenuItem modeItem)
            {
                modeItem.Checked = _documentMode == contextModes[i];
            }
        }
    }

    private static void ShowStatusMenu(ContextMenuStrip menu, Control anchor)
    {
        menu.Show(anchor, new Point(0, -menu.GetPreferredSize(Size.Empty).Height));
    }

    private void SetViewMode(EditorViewMode mode, bool save = true)
    {
        _settings.ViewMode = mode;
        _viewModeControl.SelectedIndex = (int)mode;

        _viewEditorMenuItem.Checked = mode == EditorViewMode.Editor;
        _viewSplitMenuItem.Checked = mode == EditorViewMode.Split;
        _viewPreviewMenuItem.Checked = mode == EditorViewMode.Preview;

        if (_documentMode == DocumentMode.PlainText)
        {
            _splitContainer.Panel1Collapsed = false;
            _splitContainer.Panel2Collapsed = true;
            if (save)
            {
                _settings.Save();
            }

            return;
        }

        switch (mode)
        {
            case EditorViewMode.Editor:
                _splitContainer.Panel1Collapsed = false;
                _splitContainer.Panel2Collapsed = true;
                FocusActiveEditor();
                break;

            case EditorViewMode.Preview:
                _splitContainer.Panel1Collapsed = true;
                _splitContainer.Panel2Collapsed = false;
                _ = UpdatePreviewContentAsync();
                break;

            default:
                _splitContainer.Panel1Collapsed = false;
                _splitContainer.Panel2Collapsed = false;
                ApplySplitRatio();
                _ = UpdatePreviewContentAsync();
                break;
        }

        if (save)
        {
            _settings.Save();
        }
    }

    private void ApplySplitRatio()
    {
        if (_settings.ViewMode != EditorViewMode.Split || _splitContainer.Width <= 460)
        {
            return;
        }

        const int desiredMin = 200;
        int target = (int)Math.Round(_splitContainer.Width * _settings.SplitRatio);
        int max = _splitContainer.Width - desiredMin - _splitContainer.SplitterWidth;
        if (max >= desiredMin)
        {
            _splitContainer.Panel1MinSize = 0;
            _splitContainer.Panel2MinSize = 0;
            _splitContainer.SplitterDistance = Math.Clamp(target, desiredMin, max);
            _splitContainer.Panel1MinSize = desiredMin;
            _splitContainer.Panel2MinSize = desiredMin;
        }
    }

    private void UpdateWordWrap(bool enabled, bool save = true)
    {
        _settings.WordWrap = enabled;
        _editor.WordWrap = enabled;
        _editor.ScrollBars = enabled ? ScrollBars.Vertical : ScrollBars.Both;
        _wordWrapMenuItem.Checked = enabled;
        _wrapBtn.IsChecked = enabled;
        _editorCard.HeaderBadge = enabled ? "UTF-8 • Wrap" : "UTF-8 • No Wrap";
        UpdateMinimapViewportFromEditor();

        if (save)
        {
            _settings.Save();
        }
    }

    private void UpdateSyncScroll(bool enabled, bool save = true)
    {
        _settings.SyncScroll = enabled;
        _syncScrollMenuItem.Checked = enabled;
        _previewCard.HeaderBadge = enabled ? "Live • Sync" : "Live";

        if (save)
        {
            _settings.Save();
        }
    }

    private void UpdateMinimapVisible(bool visible, bool save = true)
    {
        _settings.ShowMinimap = visible;
        _minimapHost.Visible = _hasDocument && visible;
        _minimapMenuItem.Checked = visible;
        _minimapBtn.IsChecked = visible;

        if (_hasDocument && visible)
        {
            if (_isLargeFileMode)
            {
                _minimap.SetDocumentLines(_largeEditor.Lines);
            }
            else
            {
                _minimap.SetDocumentText(_undoRedo.CurrentText);
            }

            UpdateMinimapViewportFromEditor();
        }

        if (_hasDocument && _isLoaded)
        {
            ApplySplitRatio();
        }

        if (save)
        {
            _settings.Save();
        }
    }

    private void ChangeFontSize(float delta)
    {
        _settings.EditorFontSize = Math.Clamp(_settings.EditorFontSize + delta, 8f, 26f);
        ApplyEditorFont();
        _settings.Save();
    }

    private void ResetFontSize()
    {
        _settings.EditorFontSize = 10.5f;
        ApplyEditorFont();
        _settings.Save();
    }

    private void ApplyEditorFont()
    {
        Font mono = FluentTheme.GetMonoFont(_settings.EditorFontSize);
        _editor.Font = mono;
        _largeEditor.SetEditorFont(mono);
        int pct = (int)Math.Round((_settings.EditorFontSize / 10.5f) * 100f);
        _statusZoomLabel.Text = $"{pct}%";
        UpdateMinimapViewportFromEditor();
        _ = UpdatePreviewZoomAsync();
    }

    private void SetThemeMode(AppThemeMode mode)
    {
        _settings.ThemeMode = mode;
        _settings.Save();

        bool paletteWillChange = FluentTheme.Mode != mode;
        FluentTheme.Mode = mode;

        // Refresh UI indicators (e.g., System vs Light when system is Light) without double-applying when ThemeChanged fired.
        if (!paletteWillChange || _themeBtn.IconGlyph != GetThemeIcon(mode))
        {
            ApplyTheme();
        }
    }

    private void CycleThemeMode()
    {
        AppThemeMode next = _settings.ThemeMode switch
        {
            AppThemeMode.System => AppThemeMode.Light,
            AppThemeMode.Light => AppThemeMode.Dark,
            _ => AppThemeMode.System
        };
        SetThemeMode(next);
    }

    private static string GetThemeIcon(AppThemeMode mode) => mode switch
    {
        AppThemeMode.Light => "\uE706",  // Sun
        AppThemeMode.Dark => "\uE708",   // Moon
        _ => "\uE793"                    // System / Contrast
    };

    private void ApplyTheme()
    {
        FluentPalette p = FluentTheme.Current;

        BackColor = p.LayerBackground;
        ForeColor = p.TextPrimary;

        Win11WindowChrome.ApplyToForm(this, p);

        _menuRenderer.UpdatePalette(p);
        _menuStrip.BackColor = p.ChromeBackground;
        _menuStrip.ForeColor = p.TextPrimary;
        _menuStrip.Invalidate();

        _themeSystemMenuItem.Checked = _settings.ThemeMode == AppThemeMode.System;
        _themeLightMenuItem.Checked = _settings.ThemeMode == AppThemeMode.Light;
        _themeDarkMenuItem.Checked = _settings.ThemeMode == AppThemeMode.Dark;

        _themeBtn.IconGlyph = GetThemeIcon(_settings.ThemeMode);
        _toolTip.SetToolTip(_themeBtn, $"Theme: {_settings.ThemeMode} (click to switch)");

        _commandBar.BackColor = p.ChromeBackground;
        _workspaceHost.BackColor = p.LayerBackground;
        _splitContainer.ApplyTheme(p);
        _editorCard.ApplyTheme(p);
        _previewCard.ApplyTheme(p);
        _minimapHost.BackColor = p.LayerBackground;
        _minimapCard.ApplyTheme(p);
        _minimap.ApplyTheme(p);
        _findBar.ApplyTheme(p);
        _largeFileBanner.BackColor = p.AccentSubtle;
        _largeFileBannerLabel.ForeColor = p.TextPrimary;
        _largeFileBannerLabel.BackColor = p.AccentSubtle;
        _largeFileBanner.Invalidate();
        _editorPaddingHost.BackColor = p.SurfacePrimary;
        _editor.ApplyTheme(p);
        _largeEditor.ApplyTheme(p);

        _previewFallbackLabel.BackColor = p.SurfacePrimary;
        _previewFallbackLabel.ForeColor = p.TextSecondary;

        foreach (FluentButton btn in _toolbarButtons)
        {
            btn.ApplyTheme(p);
        }

        _viewModeControl.ApplyTheme(p);

        _statusBar.BackColor = p.ChromeBackground;
        _statusFileLabel.ForeColor = p.TextSecondary;
        _statusCaretLabel.ForeColor = p.TextSecondary;
        _statusStatsLabel.ForeColor = p.TextSecondary;
        _statusFileSizeLabel.ForeColor = p.TextSecondary;
        _statusAtomicSaveLabel.ForeColor = p.Accent;
        _statusHistoryLabel.ForeColor = p.TextSecondary;
        _statusModeLabel.ForeColor = p.TextSecondary;
        _statusLineEndingLabel.ForeColor = p.TextSecondary;
        _statusZoomLabel.ForeColor = p.TextSecondary;

        _commandBar.Invalidate();
        _statusBar.Invalidate();
        _statusDot.Invalidate();

        _ = ApplyPreviewThemeAsync();
    }

    private void OpenFindBar(bool showReplace)
    {
        if (!_hasDocument)
        {
            return;
        }

        if (SupportsLivePreview && _settings.ViewMode == EditorViewMode.Preview)
        {
            SetViewMode(EditorViewMode.Split);
        }

        string initial = _isLargeFileMode ? _largeEditor.GetSelectedText() : _editor.SelectedText;
        _findBar.Open(showReplace, initial);
    }

    private void CloseFindBar()
    {
        _findBar.Visible = false;
        FocusActiveEditor();
    }

    private void FindNext(bool forward)
    {
        string query = _findBar.SearchQuery;
        if (string.IsNullOrEmpty(query))
        {
            _findBar.SetMatchStatus(string.Empty);
            return;
        }

        if (_isLargeFileMode)
        {
            (bool found, int count, bool capped) = _largeEditor.FindNext(query, _findBar.MatchCase, forward);
            if (found)
            {
                _largeEditor.Focus();
                string countText = capped ? $"{count:N0}+ matches" : $"{count:N0} {(count == 1 ? "match" : "matches")}";
                _findBar.SetMatchStatus(countText);
            }
            else
            {
                _findBar.SetMatchStatus("No matches");
            }

            return;
        }

        string text = _undoRedo.CurrentText;
        StringComparison comp = _findBar.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

        int foundIdx;
        if (forward)
        {
            int start = Math.Min(_editor.SelectionStart + _editor.SelectionLength, text.Length);
            foundIdx = text.IndexOf(query, start, comp);
            if (foundIdx < 0)
            {
                foundIdx = text.IndexOf(query, 0, comp);
            }
        }
        else
        {
            int start = Math.Max(0, _editor.SelectionStart - 1);
            foundIdx = text.Length > 0 ? text.LastIndexOf(query, start, comp) : -1;
            if (foundIdx < 0 && text.Length > 0)
            {
                foundIdx = text.LastIndexOf(query, text.Length - 1, comp);
            }
        }

        if (foundIdx >= 0)
        {
            _editor.Focus();
            _editor.SelectionStart = foundIdx;
            _editor.SelectionLength = query.Length;
            _editor.ScrollToCaret();
            int total = CountOccurrences(text, query, comp);
            _findBar.SetMatchStatus($"{total} {(total == 1 ? "match" : "matches")}");
        }
        else
        {
            _findBar.SetMatchStatus("No matches");
        }
    }

    private void ReplaceCurrent()
    {
        string query = _findBar.SearchQuery;
        if (string.IsNullOrEmpty(query))
        {
            return;
        }

        if (_isLargeFileMode)
        {
            _largeEditor.ReplaceCurrent(query, _findBar.ReplaceText, _findBar.MatchCase);
            FindNext(forward: true);
            return;
        }

        StringComparison comp = _findBar.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (string.Equals(_editor.SelectedText, query, comp))
        {
            string current = _undoRedo.CurrentText;
            int start = Math.Clamp(_editor.SelectionStart, 0, current.Length);
            int len = Math.Clamp(_editor.SelectionLength, 0, current.Length - start);
            string replacement = _findBar.ReplaceText;
            string updated = string.Concat(current.AsSpan(0, start), replacement, current.AsSpan(start + len));
            ApplyEditResult(new EditResult(updated, start, replacement.Length), "Replace");
        }

        FindNext(forward: true);
    }

    private void ReplaceAll()
    {
        string query = _findBar.SearchQuery;
        if (string.IsNullOrEmpty(query))
        {
            return;
        }

        if (_isLargeFileMode)
        {
            int replaced = _largeEditor.ReplaceAll(query, _findBar.ReplaceText, _findBar.MatchCase);
            _findBar.SetMatchStatus(replaced > 0 ? $"Replaced {replaced:N0}" : "No matches");
            return;
        }

        string current = _undoRedo.CurrentText;
        StringComparison comp = _findBar.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int count = CountOccurrences(current, query, comp);
        if (count == 0)
        {
            _findBar.SetMatchStatus("No matches");
            return;
        }

        string updated = current.Replace(query, _findBar.ReplaceText, comp);
        ApplyEditResult(new EditResult(updated, 0, 0), $"Replace all ({count})");
        _findBar.SetMatchStatus($"Replaced {count}");
    }

    private static int CountOccurrences(string text, string query, StringComparison comparison)
    {
        int count = 0;
        int idx = 0;
        while ((idx = text.IndexOf(query, idx, comparison)) >= 0)
        {
            count++;
            idx += query.Length;
        }

        return count;
    }

    #endregion

    #region Painting & Helpers

    private void LargeFileBanner_Paint(object? sender, PaintEventArgs e)
    {
        using var pen = new Pen(FluentTheme.Current.Divider, 1f);
        e.Graphics.DrawLine(pen, 0, _largeFileBanner.Height - 1, _largeFileBanner.Width, _largeFileBanner.Height - 1);
    }

    private void CommandBar_Paint(object? sender, PaintEventArgs e)
    {
        using var pen = new Pen(FluentTheme.Current.Divider, 1f);
        e.Graphics.DrawLine(pen, 0, _commandBar.Height - 1, _commandBar.Width, _commandBar.Height - 1);
    }

    private void StatusBar_Paint(object? sender, PaintEventArgs e)
    {
        using var pen = new Pen(FluentTheme.Current.Divider, 1f);
        e.Graphics.DrawLine(pen, 0, 0, _statusBar.Width, 0);
    }

    private void StatusDot_Paint(object? sender, PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Color dotColor = !_hasDocument
            ? FluentTheme.Current.TextTertiary
            : IsDocumentDirty
                ? FluentTheme.Current.DirtyDot
                : FluentTheme.Current.SavedDot;
        using var brush = new SolidBrush(dotColor);
        e.Graphics.FillEllipse(brush, 0, 0, _statusDot.Width - 1, _statusDot.Height - 1);
    }

    private static string NormalizeLineEndings(string input) =>
        LineEndingHelper.ToEditorText(input);

    private void TryApplyExecutableIcon()
    {
        try
        {
            if (!string.IsNullOrEmpty(Environment.ProcessPath) && File.Exists(Environment.ProcessPath))
            {
                Icon? extracted = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
                if (extracted is not null)
                {
                    _appIcon = extracted;
                    Icon = extracted;
                }
            }
        }
        catch
        {
            // Keep default form icon if extraction fails.
        }
    }

    private void ToggleFullScreen() => SetFullScreen(!_isFullScreen);

    private void SetFullScreen(bool enable)
    {
        if (_isFullScreen == enable)
        {
            return;
        }

        SuspendLayout();
        try
        {
            if (enable)
            {
                _preFullScreenWindowState = WindowState;
                _preFullScreenBorderStyle = FormBorderStyle;
                _preFullScreenBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;

                Screen screen = Screen.FromControl(this);
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = screen.Bounds;
                _isFullScreen = true;
            }
            else
            {
                _isFullScreen = false;
                FormBorderStyle = _preFullScreenBorderStyle;
                WindowState = FormWindowState.Normal;
                if (!_preFullScreenBounds.IsEmpty)
                {
                    Bounds = _preFullScreenBounds;
                }

                if (_preFullScreenWindowState == FormWindowState.Maximized)
                {
                    WindowState = FormWindowState.Maximized;
                }

                Win11WindowChrome.ApplyToForm(this, FluentTheme.Current);
            }
        }
        finally
        {
            ResumeLayout(performLayout: true);
        }

        _fullScreenMenuItem.Checked = _isFullScreen;
        ApplySplitRatio();
        UpdateMinimapViewportFromEditor();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F11)
        {
            ToggleFullScreen();
            return true;
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ShowAboutDialog()
    {
        using var dialog = new AboutDialog(_appIcon ?? Icon);
        dialog.ShowDialog(this);
    }

    private void DisposeAppResources()
    {
        FluentTheme.ThemeChanged -= OnFluentThemeChanged;

        if (_subscribedCoreWebView is not null)
        {
            ClearVirtualHostMapping();
            _subscribedCoreWebView.WebResourceRequested -= CoreWebView_WebResourceRequested;
            _subscribedCoreWebView.WebMessageReceived -= CoreWebView_WebMessageReceived;
            _subscribedCoreWebView.NavigationCompleted -= CoreWebView_NavigationCompleted;
            _subscribedCoreWebView.NewWindowRequested -= CoreWebView_NewWindowRequested;
            _subscribedCoreWebView.NavigationStarting -= CoreWebView_NavigationStarting;
            _subscribedCoreWebView = null;
        }

        CancelPendingIo();
        _renderTimer.Stop();
        _renderTimer.Dispose();
        _scrollSyncTimer.Stop();
        _scrollSyncTimer.Dispose();
        _largeStatsTimer.Stop();
        _largeStatsTimer.Dispose();
        _lineEndingContextMenu.Dispose();
        _modeContextMenu.Dispose();
        _toolTip.Dispose();
        _appIcon?.Dispose();
        _appIcon = null;
    }

    #endregion
}
