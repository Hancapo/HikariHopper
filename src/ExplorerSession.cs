using System.Collections.Specialized;
using System.ComponentModel;
using HikariHopper.ViewModels;
using HikariHopper.Views;

namespace HikariHopper;

/// <summary>
/// The startup session (Python: the <c>ExplorerTabs</c> handed to <c>main.qml</c>): builds the
/// <see cref="ExplorerScreen"/> into the main window, keeps the window title on the active tab and
/// keeps one <see cref="TextureEditor"/> per tab (main.qml's <c>Instantiator</c>), shown as the page of
/// a texture dictionary's tab, or as a modal over the window for a model's textures; and a <see cref="ModelPage"/> or a
/// <see cref="TextPage"/> per tab that shows a model or a text.
/// </summary>
public sealed class ExplorerSession : IStartupSession
{
    private static readonly Serilog.ILogger Logger = HikariHopper.Infrastructure.AppLog.For<ExplorerSession>();

    private readonly Dictionary<ExplorerViewModel, TextureEditor> textureEditors = [];
    // The tabs that show a model, and the editors their models' textures were opened in.
    private readonly Dictionary<ExplorerViewModel, ModelPage> modelPages = [];
    private readonly Dictionary<ExplorerViewModel, TextureEditor> modelTextureEditors = [];
    private readonly Dictionary<ExplorerViewModel, TextPage> textPages = [];
    private readonly UnsavedWork unsaved;
    private MainWindow? window;
    private ExplorerViewModel? titleBridge;
    // Whether a close is being asked about: waiting for a save under way, the prompt up, or its files being saved.
    private bool askingToClose;

    public ExplorerSession() : this(new ExplorerTabsViewModel())
    {
    }

    public ExplorerSession(ExplorerTabsViewModel tabs)
    {
        Tabs = tabs;
        unsaved = new UnsavedWork(this);
    }

    public ExplorerTabsViewModel Tabs { get; }

    public bool HasWorkspace => Tabs.ActiveBridge.HasWorkspace;

    public string GameName => Tabs.ActiveBridge.GameName;

    /// <summary>The texture editor of each open tab.</summary>
    public IReadOnlyDictionary<ExplorerViewModel, TextureEditor> TextureEditors => textureEditors;

    /// <summary>The text viewer of the tab shown; none when it shows no text.</summary>
    public TextViewer? TextViewer => TextPageOf(Tabs.ActiveBridge)?.Viewer;

    /// <summary>The page of a tab that shows a text; none for another.</summary>
    internal TextPage? TextPageOf(ExplorerViewModel tab) => textPages.GetValueOrDefault(tab);

    /// <summary>Every text open, and the tab it is on.</summary>
    internal IEnumerable<(TextViewer Viewer, ExplorerViewModel Tab)> TextViewers =>
        textPages.Where(page => page.Value.Viewer is not null).Select(page => (page.Value.Viewer!, page.Key));

    /// <summary>The image viewer while one is open.</summary>
    public ImageViewer? ImageViewer { get; private set; }

    /// <summary>The 3D viewer open over the window, for a model opened with no tab to have it; or that of the tab shown.</summary>
    public ModelViewer? ModelViewer => modelModal ?? ModelPageOf(Tabs.ActiveBridge)?.Viewer;

    private ModelViewer? modelModal;

    /// <summary>The page of a tab that shows a model; none for another.</summary>
    internal ModelPage? ModelPageOf(ExplorerViewModel tab) => modelPages.GetValueOrDefault(tab);

    /// <summary>Every 3D viewer open, and the tab it is on, or was opened from.</summary>
    internal IReadOnlyList<(ModelViewer Viewer, ExplorerViewModel? Tab)> ModelViewers =>
    [
        .. modelPages.Where(page => page.Value.Viewer is not null).Select(page => (page.Value.Viewer!, (ExplorerViewModel?)page.Key)),
        .. modelModal is { } modal ? [(modal, ModelViewerTab)] : Array.Empty<(ModelViewer, ExplorerViewModel?)>(),
    ];

    /// <summary>The texture editor a tab's model has its textures opened in: the tab's own, or one over a model's own tab.</summary>
    internal TextureEditor? ModelTextureEditor(ExplorerViewModel tab) =>
        tab.IsFileTab ? modelTextureEditors.GetValueOrDefault(tab) : textureEditors.GetValueOrDefault(tab);

    /// <summary>The tab the 3D viewer over the window was opened from.</summary>
    public ExplorerViewModel? ModelViewerTab { get; private set; }

    /// <summary>The prompt asking about unsaved files before the app or a tab closes, while it is up.</summary>
    public UnsavedFilesDialog? UnsavedPrompt { get; private set; }

    /// <summary>The last close asked about, done once it closed or was called off; for tests.</summary>
    internal Task Closing { get; private set; } = Task.CompletedTask;

    public void RestoreLastGame() => Tabs.RestoreLastGame();

    public void Attach(MainWindow mainWindow)
    {
        window = mainWindow;
        var screen = new ExplorerScreen { FileEditor = PageOf, DataContext = Tabs };
        mainWindow.ExplorerScreenHost.Content = screen;
        // A new version is offered once the window is up.
        mainWindow.Opened += (_, _) => _ = screen.Menu.Updates.CheckAtStartup();
        mainWindow.TitleBar.LeadingContent = screen.Menu;
        // Unsaved files are asked about before the window or a tab closes, and hold an update's restart back.
        mainWindow.AskBeforeClosing = AskBeforeClosing;
        Tabs.ConfirmClose = ConfirmTabClose;
        screen.Menu.Updates.Unsaved = unsaved;
        screen.Menu.ViewerMenusOf = tab => tab.IsTextTab ? TextPageOf(tab)?.Viewer?.Menus : ModelPageOf(tab)?.Viewer?.Menus;
        Tabs.PropertyChanged += OnTabsPropertyChanged;
        Tabs.Tabs.CollectionChanged += OnTabsChanged;
        foreach (ExplorerViewModel tab in Tabs.Tabs)
            AddTextureEditor(tab);
        TrackTitle();
    }

    private Avalonia.Controls.Control? PageOf(ExplorerViewModel tab) =>
        tab.IsModelTab ? ModelPageOf(tab) : tab.IsTextTab ? TextPageOf(tab) : textureEditors.GetValueOrDefault(tab);

    private void OnTabsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ExplorerTabsViewModel.ActiveBridge))
            TrackTitle();
    }

    private void TrackTitle()
    {
        if (titleBridge is not null)
            titleBridge.PropertyChanged -= OnTitleBridgeChanged;
        titleBridge = Tabs.ActiveBridge;
        titleBridge.PropertyChanged += OnTitleBridgeChanged;
        UpdateTitle();
    }

    private void OnTitleBridgeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ExplorerViewModel.HasWorkspace) or nameof(ExplorerViewModel.TabTitle))
            UpdateTitle();
    }

    private void UpdateTitle()
    {
        if (window is not null)
            window.Title = MainWindow.TitleFor(Tabs.ActiveBridge.HasWorkspace, Tabs.ActiveBridge.TabTitle);
    }

    private void OnTabsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (ExplorerViewModel tab in textureEditors.Keys.Where(tab => !Tabs.Tabs.Contains(tab)).ToList())
        {
            textureEditors.Remove(tab, out TextureEditor? editor);
            editor?.Destroy();
            tab.TextFileOpened -= OnTextFileOpened;
            tab.ImageFileOpened -= OnImageFileOpened;
            tab.ModelFileOpened -= OnModelFileOpened;
            tab.ModelTexturesMade -= OnModelTexturesMade;
            tab.KindLeft -= OnKindLeft;
            OnKindLeft(tab, TabFileKind.Model);
            OnKindLeft(tab, TabFileKind.Text);
            if (modelTextureEditors.Remove(tab, out TextureEditor? over))
                over.Destroy();
        }
        foreach (ExplorerViewModel tab in Tabs.Tabs)
            AddTextureEditor(tab);
    }

    private void AddTextureEditor(ExplorerViewModel tab)
    {
        if (textureEditors.ContainsKey(tab))
            return;
        textureEditors[tab] = new TextureEditor(tab.TextureViewer, tab.IsFileTab ? tab : null) { Anchor = window?.ExplorerScreenHost };
        tab.TextFileOpened += OnTextFileOpened;
        tab.ImageFileOpened += OnImageFileOpened;
        tab.ModelFileOpened += OnModelFileOpened;
        tab.ModelTexturesMade += OnModelTexturesMade;
        tab.KindLeft += OnKindLeft;
    }

    private void OnModelTexturesMade(object? sender, TextureViewerViewModel textures)
    {
        if (sender is ExplorerViewModel tab)
            modelTextureEditors[tab] = new TextureEditor(textures) { Anchor = window?.ExplorerScreenHost };
    }

    // The page of the files of a kind the tab shows no more; a dictionary's editor is there for the next.
    private void OnKindLeft(object? sender, TabFileKind kind)
    {
        if (sender is not ExplorerViewModel tab)
            return;
        if (kind == TabFileKind.Model && modelPages.Remove(tab, out ModelPage? models))
            models.Destroy();
        else if (kind == TabFileKind.Text && textPages.Remove(tab, out TextPage? texts))
            texts.Destroy();
    }

    private void OnModelFileOpened(object? sender, ModelFile file)
    {
        Logger.Information("Opening {File} in the model viewer", file.Name);
        if (sender is ExplorerViewModel { IsFileTab: true } tab)
        {
            if (!modelPages.TryGetValue(tab, out ModelPage? page))
                modelPages[tab] = page = new ModelPage(tab);
            page.Show(file);
            return;
        }
        modelModal?.Close();
        var viewer = new ModelViewer(file) { Anchor = window?.ExplorerScreenHost };
        modelModal = viewer;
        ModelViewerTab = sender as ExplorerViewModel;
        viewer.Closed += (_, _) =>
        {
            if (ReferenceEquals(modelModal, viewer))
            {
                modelModal = null;
                ModelViewerTab = null;
            }
        };
        viewer.Present();
    }

    private void OnImageFileOpened(object? sender, ImageViewerViewModel image)
    {
        Logger.Information("Opening an image in the image viewer");
        ImageViewer?.Close();
        var viewer = new ImageViewer(image) { Anchor = window?.ExplorerScreenHost };
        ImageViewer = viewer;
        // Let go of it once closed: it holds the decoded image.
        viewer.Closed += (_, _) =>
        {
            if (ReferenceEquals(ImageViewer, viewer))
                ImageViewer = null;
        };
        viewer.Present();
    }

    private void OnTextFileOpened(object? sender, TextFile file)
    {
        if (sender is not ExplorerViewModel { IsFileTab: true } tab)
            return;
        Logger.Information("Opening {File} in the text viewer", file.Document.Name);
        if (!textPages.TryGetValue(tab, out TextPage? page))
            textPages[tab] = page = new TextPage(tab);
        page.Show(file);
    }

    // ---------------- Closing with files unsaved ----------------

    /// <summary>
    /// The window is about to close: it does, at once, with nothing unsaved; otherwise it stays, the files are asked
    /// about (once a save under way is written), and it closes once they are saved or let go.
    /// </summary>
    private bool AskBeforeClosing()
    {
        if (askingToClose)
            return false;
        if (!unsaved.Busy() && unsaved.Files().Count == 0)
            return true;
        Closing = AskThenClose(null, () => window?.CloseWithoutAsking());
        return false;
    }

    /// <summary>A tab is about to close: as the window, for the files it has unsaved and the viewers it opened.</summary>
    private void ConfirmTabClose(ExplorerViewModel tab, Action close)
    {
        if (askingToClose)
            return;
        Closing = AskThenClose(tab, () =>
        {
            // What the tab opened goes with it, its changes saved or let go by now.
            if (ReferenceEquals(ModelViewerTab, tab))
                modelModal?.CloseWithoutAsking();
            close();
        });
    }

    /// <summary>
    /// Waits for the saves under way in <paramref name="tab"/> (or anywhere), then asks about what is still unsaved
    /// and runs <paramref name="close"/> once it is saved or let go: at once with nothing unsaved. A save that fails
    /// stops the closing, and its editor is brought forward, where it says why; nothing is let go.
    /// </summary>
    private async Task AskThenClose(ExplorerViewModel? tab, Action close)
    {
        askingToClose = true;
        try
        {
            await unsaved.WhenIdle(tab);
            IReadOnlyList<UnsavedFile> files = unsaved.Files(tab);
            if (files.Count == 0)
            {
                close();
                return;
            }
            if (window?.ExplorerScreenHost is not { } anchor)
                return;
            var prompt = new UnsavedFilesDialog(files, tab is null ? "HikariHopper closes" : "the tab closes");
            UnsavedPrompt = prompt;
            UnsavedChoice choice = await prompt.Ask(anchor);
            if (choice == UnsavedChoice.Cancel)
                return;
            if (choice == UnsavedChoice.Save)
            {
                UnsavedFile? failed = await UnsavedWork.SaveAll(files);
                prompt.Close();
                if (failed is not null)
                {
                    failed.BringForward();
                    return;
                }
            }
            close();
        }
        finally
        {
            UnsavedPrompt = null;
            askingToClose = false;
        }
    }
}
