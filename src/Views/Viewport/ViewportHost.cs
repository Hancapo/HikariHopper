using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using HikariHopper.Rendering;

namespace HikariHopper.Views;

/// <summary>
/// The 3D viewport in the window (after RedFury's WebGpuHost): Avalonia lays out a child window, and WebGPU draws
/// into its swap chain. A left drag orbits the camera and the wheel zooms; with the free camera, a left or right drag
/// looks around, W, A, S, D, Q and E fly (Shift faster), and the wheel sets how fast.
/// </summary>
/// <remarks>
/// The free camera looks as RedFury's prototype world viewer did: by the mouse's raw motion (WM_INPUT), unaffected by the pointer's
/// acceleration and the screen's edges, gathered between frames and turned once a frame, the pointer hidden and kept in
/// the view while it drags, and put back where the drag began. Frames are drawn above the streaming workers' priority,
/// which otherwise held them back while flying.
/// </remarks>
/// <remarks>
/// Frames are drawn on <c>WM_PAINT</c>, which Windows sends only once pending input and posted messages (Avalonia's
/// dispatcher work too) are handled; a <see cref="DisplayPacer"/> asks for one per vertical blank. Dispatcher
/// priorities can't pace frames: while mouse input is pending, Avalonia defers its work to a 10-16 ms timer, which
/// stalled frames during drags.
/// </remarks>
internal sealed partial class ViewportHost : NativeControlHost
{
    private static readonly Serilog.ILogger Logger = Infrastructure.AppLog.For<ViewportHost>();

    // The hosts by their window, for the window procedure, which is a static entry point.
    private static readonly Dictionary<nint, ViewportHost> Hosts = [];

    private ViewportRenderer? renderer;
    private DisplayPacer? pacer;
    private readonly FrameWait wait = new();
    private nint hwnd;
    private nint mainWindow;
    private nint previousProcedure;
    private volatile bool chained;
    // When the last frame asked for the next itself (a Stopwatch timestamp), read by the pacer's thread.
    private long chainedAt;
    // Read by the pacer's thread too.
    private volatile bool drawing;

    // Whether a vertical blank went by while a frame was drawn.
    private volatile bool blankWhileDrawing;

    // Whether a frame is asked for and not drawn yet: its paint comes after every other message, so what streams between
    // frames would go on in front of it.
    private volatile bool frameDue;
    private bool stopped;
    private bool dragging;
    private int mouseX;
    private int mouseY;
    // Where the left button went down, and whether it moved off it: a press that doesn't is a click, which picks.
    private int pressX;
    private int pressY;
    private bool pressMoved;
    private int[] picked = [];
    private int surfaceWidth;
    private int surfaceHeight;
    // What is framed, the world's origin until a file says where its content is; and what is shown.
    private CommonFury.Numerics.Aabb3 framed = new(new(-5), new(5));
    private ViewportMesh? shown;
    private DrawableScene? surfaces;
    private float hours = DayCycle.DefaultHours;
    private SkyPath sky = SkyPath.Game;
    private bool[]? partsShown;
    private ViewportSegment[] overlays = [];
    private ViewportVertex[] solid = [];
    private ViewportVertex[] bones = [];
    private bool free;
    private long flown;

    // The free camera's look: whether a drag turns it, the raw motion gathered since the last frame, how far the drag
    // has gone (a press that goes nowhere is a click), whether raw motion arrives (not over remote desktop, whose mouse
    // is absolute: the pointer's moves turn it then), whether the pointer is hidden, and where it was pressed.
    private bool looking;
    private int lookX;
    private int lookY;
    private int lookTravel;
    private bool rawLook;
    private bool pointerHidden;
    private ScreenPoint pressedAt;

    // The look with no button held (HoldLook): whether it has the mouse, and the press made meanwhile, whose release clicks.
    private bool held;
    private uint heldPress;
    private bool lookAlways;

    // Where the pointer was over a handle being dragged, and the camera then: flying drags it too.
    private (int X, int Y) handleAt;
    private OrbitCamera.State handleCamera;

    // How far from the view's middle a hidden pointer can go with the look held, in pixels.
    private const int HeldRoom = 100;

    // The pointer it showed before it hid it: the view's window has none of its own for Windows to put back.
    private nint shownCursor;

    // Raw motion counts to the camera's look in pixels: RedFury's 0.003 radians a count.
    private const float LookPerCount = .5f;

    // The longest step the camera flies in a frame, as RedFury's: a slow frame doesn't throw it forward, and a pause
    // (a hidden viewport) doesn't fly it at all.
    private const double LongestFlight = 1.0 / 20, Pause = .25;

    /// <summary>The renderer, once the window exists and WebGPU has started.</summary>
    public ViewportRenderer? Renderer => renderer;

    /// <summary>Points the camera at a box in the world, from a distance that shows it whole, over a grid under it.</summary>
    public void Frame(CommonFury.Numerics.Aabb3 box)
    {
        framed = box;
        left = null;
        renderer?.Frame(box);
    }

    // Where the camera was as the view stopped, its tab left for another: it starts again there, unless something else
    // is framed meanwhile.
    private OrbitCamera.State? left;

    /// <summary>
    /// Lets go of the viewer whose view it was, for another to have it: nothing of it is told any more, and what it draws
    /// stays until the next shows something. The camera's mode and the time of day are as they were.
    /// </summary>
    internal void Release()
    {
        Clicked = null;
        PixelClicked = null;
        CameraTurned = null;
        SpeedChanged = null;
        GraphicsChanged = null;
        Drawing = null;
        Started = null;
        Failed = null;
        EscapePressed = null;
        CommandPressed = null;
        ShortcutPressed = null;
        KeyForwarded = null;
    }

    private (double Radius, bool Left, bool Right) corners;

    /// <summary>
    /// Rounds the view's corners on a side or both, as the panel it is in has them: a native window isn't cut by it, so
    /// it draws the window's base colour there.
    /// </summary>
    internal void RoundCorners(double radius, bool left, bool right)
    {
        if (corners == (radius, left, right))
            return;
        corners = (radius, left, right);
        ApplyCorners();
    }

    private void ApplyCorners()
    {
        if (renderer is null)
            return;
        double scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        renderer.Corners = new ViewCorners((float)(corners.Radius * scale), corners.Left, corners.Right, ViewportPalette.ToLinear(Rendering.ThemeColours.WindowBg));
    }

    /// <summary>Whether the sun casts shadows: the graphics setting, which every viewer draws with.</summary>
    public bool Shadows
    {
        get => Core.GraphicsSettings.Shadows;
        set => Core.GraphicsSettings.Shadows = value;
    }

    /// <summary>The graphics settings changed and the renderer draws with them; a viewer shows them on its buttons.</summary>
    public event Action? GraphicsChanged;

    // The graphics settings, to the renderer: they apply from its next frame.
    private void ApplyGraphics()
    {
        if (renderer is null)
            return;
        renderer.Antialiasing = Core.GraphicsSettings.Antialiasing;
        renderer.Bloom = Core.GraphicsSettings.Bloom;
        renderer.AmbientOcclusion = Core.GraphicsSettings.AmbientOcclusion;
        renderer.Shadows = Core.GraphicsSettings.Shadows;
        renderer.ShadowResolution = Core.GraphicsSettings.ShadowResolution;
        renderer.Anisotropy = Core.GraphicsSettings.Anisotropy;
        renderer.RenderScale = Core.GraphicsSettings.RenderScale / 100f;
        renderer.ReflectionWidth = (uint)Core.GraphicsSettings.ReflectionWidth;
        renderer.UnlockedFrameRate = unlocked = Core.GraphicsSettings.FrameRate == Core.GraphicsSettings.UnlockedFrameRate;
        LimitPacer();
    }

    // Frames drawn one after another, as fast as they go, rather than at the pacer's ticks (GraphicsSettings.FrameRate),
    // while the app is in front or may go as fast behind other programs.
    private volatile bool unlocked;

    private bool Chains => unlocked && pacer is not { HeldBack: true };

    private void LimitPacer()
    {
        int rate = Core.GraphicsSettings.FrameRate;
        double front = rate > 0 ? 1.0 / rate : 0;
        pacer?.Limit(front, Core.GraphicsSettings.LimitInBackground ? 1.0 / Core.GraphicsSettings.BackgroundFrameRate : front);
    }

    // Some make the frame's targets or the materials again, which a GPU out of room or lost can't.
    private void OnGraphicsChanged()
    {
        try
        {
            ApplyGraphics();
        }
        catch (Exception error) when (Rendering.GpuDevice.IsFailure(error))
        {
            Fail(error);
        }
        GraphicsChanged?.Invoke();
    }

    // The settings are followed while the viewer is on screen, so a closed one isn't kept alive by them; attached, it
    // catches up with any change made while it wasn't.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Kept, as the window can't be asked for any more once the viewport is out of it.
        mainWindow = TopLevel.GetTopLevel(this)?.TryGetPlatformHandle()?.Handle ?? 0;
        Core.GraphicsSettings.Changed += OnGraphicsChanged;
        OnGraphicsChanged();
        FollowDebugSettings();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Core.GraphicsSettings.Changed -= OnGraphicsChanged;
        LeaveDebugSettings();
        // Its window goes, with the keyboard if it has it: the main window has it from now on.
        if (hwnd != 0 && GetFocus() == hwnd && mainWindow != 0)
            SetFocus(mainWindow);
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Whether the camera flies rather than orbits.</summary>
    public bool FreeCamera
    {
        get => free;
        set
        {
            free = value;
            if (renderer is not null)
                renderer.Camera.Free = value;
        }
    }

    private bool world;
    private long lastFrame;

    /// <summary>Whether the view shows a game's world (<see cref="ViewportRenderer.WorldShown"/>).</summary>
    public bool World
    {
        get => world;
        set
        {
            world = value;
            if (renderer is not null)
                renderer.WorldShown = value;
        }
    }

    /// <summary>
    /// Before each frame is drawn, on the UI thread, with the seconds since the one before: what streams a world in
    /// does its part then.
    /// </summary>
    internal event Action<ViewportRenderer, float>? Drawing;

    /// <summary>How fast the free camera flies, in metres a second.</summary>
    public float FreeSpeed
    {
        get => renderer?.Camera.Speed ?? 0;
        set => renderer?.Camera.FlyAt(value);
    }

    /// <summary>The wheel changed how fast the free camera flies.</summary>
    public event Action<float>? SpeedChanged;

    /// <summary>How many times faster it flies with Shift.</summary>
    public float Boost { get; set; } = 4;

    /// <summary>How far the free camera turns for the mouse's motion, of the usual.</summary>
    public float LookScale { get; set; } = 1;

    private float fieldOfView = OrbitCamera.UsualFieldOfView;

    /// <summary>How much of what's before it the camera takes in from top to bottom, in degrees.</summary>
    public float FieldOfView
    {
        get => fieldOfView;
        set
        {
            fieldOfView = value;
            if (renderer is not null)
                renderer.Camera.FieldOfView = value;
        }
    }

    /// <summary>Gives the viewport the keyboard, for the free camera's keys.</summary>
    public void FocusViewport()
    {
        if (hwnd != 0 && IsEffectivelyVisible)
            SetFocus(hwnd);
    }

    /// <summary>Gives the viewport the keyboard if that window, over it, has it.</summary>
    internal void TakeKeyboardFrom(nint window)
    {
        if (GetFocus() == window)
            FocusViewport();
    }

    /// <summary>Draws these triangles over the drawable, its collision's picked shape, in place of any before.</summary>
    internal void ShowSolid(ViewportVertex[] triangles)
    {
        solid = triangles;
        renderer?.ShowSolid(triangles);
    }

    /// <summary>The corners of the collision's picked shape, three a triangle, and the lines drawn over the drawable; for tests.</summary>
    internal IReadOnlyList<ViewportVertex> Solid => solid;

    internal IReadOnlyList<ViewportSegment> Overlays => overlays;

    /// <summary>Draws a skeleton's shapes over the drawable, in place of any before.</summary>
    internal void ShowBones(ViewportVertex[] triangles)
    {
        bones = triangles;
        renderer?.ShowBones(triangles);
    }

    /// <summary>The corners of the bones' shapes drawn over the drawable, three a triangle; for tests.</summary>
    internal IReadOnlyList<ViewportVertex> Bones => bones;

    /// <summary>Draws these lines over the drawable (its skeleton, bounds or lights), in place of any before.</summary>
    internal void ShowOverlays(ViewportSegment[] segments)
    {
        overlays = segments;
        renderer?.ShowOverlays(segments);
    }

    /// <summary>Outlines these of the drawable's parts, by index, as picked; none outlines none.</summary>
    internal void Pick(IEnumerable<int> parts)
    {
        picked = [.. parts];
        renderer?.Pick(picked);
    }

    /// <summary>The parts outlined, by index.</summary>
    internal IReadOnlyList<int> Picked => picked;

    /// <summary>Raised when the view is clicked without dragging, with the ray from the eye through the pointer, in the world.</summary>
    public event Action<System.Numerics.Vector3, System.Numerics.Vector3>? Clicked;

    /// <summary>
    /// A click that didn't drag, at a pixel of the view (as the renderer's frame has them), whether it was the right
    /// button's, and whether Ctrl or Shift was down: the world picks there, or adds to what's picked.
    /// </summary>
    internal event Action<int, int, bool, bool>? PixelClicked;

    /// <summary>Draws only the drawable's parts marked true, one flag per part.</summary>
    internal void ShowParts(bool[] shown)
    {
        partsShown = shown;
        renderer?.ShowParts(shown);
    }

    /// <summary>Turns the camera to a box (a part of what is shown), leaving what was framed, and the ground, as they are.</summary>
    public void Focus(CommonFury.Numerics.Aabb3 box)
    {
        renderer?.Focus(box);
        InvalidateVisual();
    }

    /// <summary>The camera's right, up and forward in the world, for the axes gizmo; a new camera's before the GPU starts.</summary>
    public (System.Numerics.Vector3 Right, System.Numerics.Vector3 Up, System.Numerics.Vector3 Forward) CameraBasis
    {
        get
        {
            Rendering.OrbitCamera camera = renderer?.Camera ?? Unstarted;
            return (camera.Right, camera.Up, camera.Forward);
        }
    }

    private static readonly Rendering.OrbitCamera Unstarted = new();

    /// <summary>Raised after a frame that turned the camera, on the UI thread.</summary>
    public event Action? CameraTurned;

    // How the camera was turned at the last frame, to tell when it turns.
    private (float Yaw, float Pitch) turned = (float.NaN, float.NaN);

    /// <summary>Looks from along a world axis, as the gizmo asks.</summary>
    public void LookFrom(System.Numerics.Vector3 axis)
    {
        if (renderer is null)
            return;
        // Framed first, as F frames it, so the view shows it whole from that side wherever the camera was.
        renderer.Frame(framed);
        renderer.Camera.LookFrom(axis);
        CameraTurned?.Invoke();
    }

    /// <summary>Orbits the camera (or turns it, flying) by a drag in pixels, as a drag on the view does.</summary>
    public void Turn(float dx, float dy)
    {
        if (renderer?.Camera is not { } camera)
            return;
        if (camera.Free)
            camera.Look(dx, dy);
        else
            camera.Orbit(dx, dy);
    }

    // Where the camera goes once the renderer starts, if somewhere was asked for before it did.
    private (System.Numerics.Vector3 Eye, float Yaw, float Pitch)? placed;

    /// <summary>Puts the camera's eye somewhere, looking along a yaw and pitch: now, or once the viewport starts.</summary>
    public void Place(System.Numerics.Vector3 eye, float yaw, float pitch)
    {
        placed = (eye, yaw, pitch);
        if (renderer is not null)
            renderer.Camera.Place(eye, yaw, pitch);
    }

    /// <summary>Where the camera's eye is and where it looks; null before the viewport starts.</summary>
    public (System.Numerics.Vector3 Eye, float Yaw, float Pitch)? CameraSpot =>
        renderer?.Camera is { } camera ? (camera.Eye, camera.Yaw, camera.Pitch) : null;

    /// <summary>Points the camera back at what was framed last.</summary>
    public void Reframe() => renderer?.Frame(framed);

    /// <summary>The time of day the light is the game's at, 0 to 24 hours.</summary>
    public float Hours => hours;

    /// <summary>Lights the scene as the game does at this time of day.</summary>
    public void SetTime(float value)
    {
        hours = value;
        renderer?.SetTime(value);
    }

    /// <summary>The sun's and moon's paths across the sky, the game's <c>time.xml</c>'s.</summary>
    public SkyPath Sky
    {
        get => sky;
        set
        {
            sky = value;
            renderer?.SetSky(value);
            InvalidateVisual();
        }
    }

    /// <summary>Shows these triangles in place of anything before; again, after the marks it shows changed.</summary>
    public void Show(ViewportMesh? mesh)
    {
        shown = mesh;
        surfaces = null;
        renderer?.Show(mesh);
        InvalidateVisual();
    }

    /// <summary>Shows a drawable's surfaces in place of anything before.</summary>
    internal void Show(DrawableScene? drawable)
    {
        surfaces = drawable;
        partsShown = null;
        picked = [];
        overlays = [];
        solid = [];
        bones = [];
        motion = null;
        shown = null;
        renderer?.Show(drawable);
    }

    private Rendering.Animation.ModelMotion? motion;

    /// <summary>Moves the drawable shown as <paramref name="motion"/>, one of it, has it, each frame; until another is shown.</summary>
    internal void Animate(Rendering.Animation.ModelMotion? motion)
    {
        this.motion = motion;
        renderer?.Animate(motion);
    }

    /// <summary>
    /// Draws the drawable shown's material <paramref name="index"/> as the scene now has it, after its values were edited.
    /// </summary>
    internal void UpdateMaterial(int index)
    {
        if (surfaces is not null && index >= 0 && index < surfaces.Materials.Count)
            renderer?.UpdateMaterial(index, surfaces.Materials[index]);
    }

    /// <summary>WebGPU started, with the GPU it draws with.</summary>
    public event Action<string>? Started;

    /// <summary>WebGPU failed to start or to draw; the viewport stops.</summary>
    public event Action<Exception>? Failed;

    /// <summary>Escape was pressed while the viewport had the keyboard.</summary>
    public event Action? EscapePressed;

    /// <summary>A letter was pressed with Ctrl, without Alt, while the viewport had the keyboard (Ctrl+Z, say), and whether with Shift.</summary>
    public event Action<char, bool>? CommandPressed;

    /// <summary>A letter, a digit or space was pressed while the viewport had the keyboard, without Ctrl or Alt: a shortcut.</summary>
    public event Action<char>? ShortcutPressed;

    /// <summary>
    /// Whether W and S, which fly the camera, are shortcuts too: tapped, one is told as the others are, once let go of;
    /// held, or pressed on the move, it flies.
    /// </summary>
    public bool ToolKeys { get; set; }

    /// <summary>
    /// Whether the mouse turns the free camera with no button held, once it has it (<see cref="HoldLook"/>, or a click on
    /// the view): the pointer is hidden, and what a click or a drag is on is what's in the view's middle.
    /// </summary>
    public bool LookAlways
    {
        get => lookAlways;
        set
        {
            lookAlways = value;
            if (!value)
                ReleaseLook();
        }
    }

    /// <summary>Whether the mouse turns the camera now with no button held.</summary>
    public bool LookHeld => held;

    /// <summary><see cref="LookHeld"/> changed; inside the window's message, so only quick.</summary>
    public event Action? LookHeldChanged;

    /// <summary>Has the mouse turn the camera with no button held, until <see cref="ReleaseLook"/> or the keyboard goes elsewhere.</summary>
    public void HoldLook()
    {
        if (!lookAlways || held || handleDragging || stopped || renderer is not { Camera.Free: true })
            return;
        FocusViewport();
        // Not in front, or hidden: the pointer is someone else's. (A test's view has no window.)
        if (hwnd != 0 && GetFocus() != hwnd)
            return;
        EndLook();
        BeginLook(hwnd);
        (held, heldPress, pressMoved) = (true, 0, true);
        if (hwnd != 0)
        {
            pointerHidden = true;
            shownCursor = SetCursor(0);
            ConfineCursor(hwnd);
        }
        LookHeldChanged?.Invoke();
    }

    /// <summary>Gives the pointer back, where it was; false if the look didn't have it.</summary>
    public bool ReleaseLook()
    {
        if (!held)
            return false;
        EndLook();
        ReleaseHandle();
        return true;
    }

    private void ReleaseHandle()
    {
        if (!handleDragging)
            return;
        handleDragging = false;
        HandleReleased?.Invoke();
    }

    private (int X, int Y) Middle => (surfaceWidth / 2, surfaceHeight / 2);

    // Before each frame: with the look held, the pointer is the view's middle; and a handle being dragged goes with a
    // camera that moved under a pointer that didn't.
    private void TellPointer(OrbitCamera camera)
    {
        if (held)
        {
            handleAt = Middle;
            PointerMoved?.Invoke(handleAt.X, handleAt.Y);
        }
        if (handleDragging && camera.Current != handleCamera)
        {
            handleCamera = camera.Current;
            HandleDragged?.Invoke(handleAt.X, handleAt.Y);
        }
    }

    // W or S pressed from a standstill, while they are shortcuts, and when: a tap if it's let go of before it flies. None otherwise.
    private char tapped;
    private long tappedAt;

    // When the keys last moved the camera.
    private long flewAt;

    /// <summary>
    /// How long a letter that may be a tap is down before it flies, and is one no more: what has moved the camera was
    /// meant to. The shorter, the less it's felt.
    /// </summary>
    internal static readonly TimeSpan TapWait = TimeSpan.FromMilliseconds(150);

    // How long after the camera last moved it's still on the move: a letter pressed then flies at once.
    private static readonly TimeSpan OnTheMove = TimeSpan.FromMilliseconds(350);

    private bool JustFlew => flewAt != 0 && Hikari.MotionClock.Since(flewAt) < OnTheMove;

    /// <summary>Whether a letter that's down isn't flying yet, as it may be a tap.</summary>
    internal bool Waits(char key) => tapped == key && Hikari.MotionClock.Since(tappedAt) < TapWait;

    // Whether another letter that flies is down.
    private static bool WithAnother(char key) => "WASDQE".Any(other => other != key && Held(other));

    private static bool Flies(nuint key) => (char)key is 'W' or 'A' or 'S' or 'D' or 'Q' or 'E';

    // A press the view's own handle took (HandlePressed), dragged until the button goes up or the capture is lost.
    private bool handleDragging;

    /// <summary>
    /// Asked on a left press, with its pixel in the swap chain: true takes it for a handle of the view's own (the world's
    /// gizmo), which <see cref="HandleDragged"/> then follows, rather than for the camera. Called inside the window's
    /// message, so only quick and with no drawing.
    /// </summary>
    internal Func<int, int, bool>? HandlePressed { get; set; }

    /// <summary>The pointer moved, in swap chain pixels, while a press <see cref="HandlePressed"/> took is held.</summary>
    internal Action<int, int>? HandleDragged { get; set; }

    /// <summary>The press <see cref="HandlePressed"/> took ended: its button went up, or the capture was lost.</summary>
    internal Action? HandleReleased { get; set; }

    /// <summary>The pointer moved over the view, in swap chain pixels, with no button held.</summary>
    internal Action<int, int>? PointerMoved { get; set; }

    /// <summary>Asked as the wheel turns, with its steps: true takes them, rather than the camera.</summary>
    internal Func<float, bool>? WheelTurned { get; set; }

    /// <summary>Delete was pressed while the viewport had the keyboard.</summary>
    public event Action? DeletePressed;

    /// <summary>The swap chain's size in pixels, which the pointer's pixels are in.</summary>
    internal (int Width, int Height) SurfaceSize => (surfaceWidth, surfaceHeight);

    /// <summary>
    /// A key the window's shortcuts handle (F6, Alt+Left, Alt+Right, PageUp, PageDown, Back) was pressed while the viewport had the keyboard, which
    /// the window never sees then: named as <see cref="WindowShortcut"/> names it.
    /// </summary>
    public event Action<string>? KeyForwarded;

    /// <summary>Forwards a key as if it had been pressed in the view; for tests, which have no native window.</summary>
    internal void ForwardKey(string key) => KeyForwarded?.Invoke(key);

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("The 3D viewport needs Windows.");
        IPlatformHandle handle = base.CreateNativeControlCore(parent);
        hwnd = handle.Handle;
        stopped = false;
        Hosts[hwnd] = this;
        unsafe
        {
            previousProcedure = SetWindowLongPtrW(hwnd, -4, (nint)(delegate* unmanaged<nint, uint, nuint, nint, nint>)&WindowProcedure);
        }
        Dispatcher.UIThread.Post(Start, DispatcherPriority.Loaded);
        return handle;
    }

    private void Start()
    {
        // Once per window: a second renderer would make a second surface for it, which loses the GPU device.
        if (stopped || hwnd == 0 || renderer is not null)
            return;
        // Not while the GPU's warm-up has the device: the renderer would wait for it here, on the UI thread, and stop the
        // whole window for as long as the warm-up takes, seconds after the app starts. Started once it's done.
        if (Rendering.GpuDevice.WarmingUp is { IsCompleted: false } warming)
        {
            warming.ContinueWith(_ => Dispatcher.UIThread.Post(Start, DispatcherPriority.Loaded), TaskScheduler.Default);
            return;
        }
        try
        {
            (surfaceWidth, surfaceHeight) = ClientSize();
            renderer = new ViewportRenderer(hwnd, GetModuleHandleW(null), surfaceWidth, surfaceHeight);
            renderer.Frame(framed);
            if (left is { } camera)
                renderer.Camera.Restore(camera);
            if (placed is { } spot)
                renderer.Camera.Place(spot.Eye, spot.Yaw, spot.Pitch);
            renderer.SetSky(sky);
            renderer.SetTime(hours);
            ApplyGraphics();
            renderer.Camera.Free = free;
            renderer.Camera.FieldOfView = fieldOfView;
            renderer.WorldShown = world;
            renderer.OcclusionCulling = true;
            ApplyCorners();
            if (surfaces is not null)
            {
                renderer.Show(surfaces);
                if (partsShown is not null)
                    renderer.ShowParts(partsShown);
                renderer.Pick(picked);
                renderer.ShowOverlays(overlays);
                renderer.ShowSolid(solid);
                renderer.ShowBones(bones);
                renderer.Animate(motion);
            }
            else
                renderer.Show(shown);
            pacer = new DisplayPacer(hwnd, RequestFrame);
            LimitPacer();
            Started?.Invoke(renderer.AdapterName);
        }
        catch (Exception error) when (Rendering.GpuDevice.IsFailure(error) || error is NotSupportedException or DllNotFoundException
            or EntryPointNotFoundException or TimeoutException)
        {
            Fail(error);
        }
    }

    private (int Width, int Height) ClientSize()
    {
        GetClientRect(hwnd, out ClientRect rect);
        return (Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));
    }

    // On the pacer's thread, once per vertical blank, unless frames take longer than that and already chain.
    private void RequestFrame()
    {
        if (stopped)
            return;
        // A blank while a frame is drawn: its paint would be dropped (left to that frame), so the frame asks for the
        // next itself when it ends. Without this, a frame that started late and straddled a blank waited for the one
        // after: 30 frames a second from frames well under a refresh.
        if (drawing)
        {
            blankWhileDrawing = true;
            // Unless it ended just now, having looked before this was told: the blank would be lost, and its frame with it.
            if (drawing)
                return;
        }
        if (!chained || ChainLapsed(Volatile.Read(ref chainedAt), Stopwatch.GetTimestamp()))
        {
            frameDue = true;
            InvalidateRect(hwnd, 0, 0);
        }
    }

    /// <summary>
    /// How long a frame's ask for the next (<see cref="chained"/>) keeps the pacer from asking. Its paint comes within
    /// milliseconds; one that never comes, as in a minimized window (whose viewport is sent none, then none when it's
    /// restored either), left the pacer never asking again and the view frozen until the window was resized.
    /// </summary>
    internal const double ChainPatience = .1;

    /// <summary>Whether a frame that asked for the next at <paramref name="chainedAt"/> has had it by <paramref name="now"/> or never will.</summary>
    internal static bool ChainLapsed(long chainedAt, long now) => Stopwatch.GetElapsedTime(chainedAt, now).TotalSeconds > ChainPatience;

    /// <summary>Draws a frame at once, for a view whose size is on its way somewhere: its own wait for the window's messages to run out.</summary>
    internal void DrawNow()
    {
        if (!drawing && hwnd != 0)
            Draw();
    }

    private void Draw()
    {
        // Frames are drawn on this (UI) thread; the streaming workers filling the cores held them back 30 to 100 ms at a
        // time while flying (RedFury's finding): the frames come first.
        if (Thread.CurrentThread.Priority != ThreadPriority.AboveNormal)
            Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
        long start = Stopwatch.GetTimestamp();
        blankWhileDrawing = frameDue = false;
        drawing = true;
        bool drew = false, waits = false, chains = Chains;
        try
        {
            if (stopped || renderer is null || !IsEffectivelyVisible)
                wait.Forget();
            else if (!renderer.WaitForRoom(wait.Next(chains)))
            {
                wait.GaveUp(start);
                waits = true;
            }
            else
            {
                start = wait.Started(start);
                (int width, int height) = ClientSize();
                if (width != surfaceWidth || height != surfaceHeight)
                {
                    renderer.Resize(width, height);
                    ApplyCorners();
                    (surfaceWidth, surfaceHeight) = (width, height);
                    if (held)
                        ConfineCursor(hwnd);
                }
                Fly(renderer.Camera);
                TellPointer(renderer.Camera);
                long now = Stopwatch.GetTimestamp();
                // A pause (a hidden viewport) isn't one long frame.
                float seconds = lastFrame == 0 ? 0 : (float)Math.Min(Stopwatch.GetElapsedTime(lastFrame, now).TotalSeconds, .25);
                lastFrame = now;
                Drawing?.Invoke(renderer, seconds);
                // The exposure eases over the frames' times, as the game's does.
                renderer.FrameSeconds = seconds;
                drew = renderer.Draw();
                if (drew)
                {
                    frameTimes.Add(seconds);
                    FrameDrawnForPerformance();
                }
                if ((renderer.Camera.Yaw, renderer.Camera.Pitch) != turned)
                {
                    turned = (renderer.Camera.Yaw, renderer.Camera.Pitch);
                    CameraTurned?.Invoke();
                }
            }
        }
        catch (Exception error) when (Rendering.GpuDevice.IsFailure(error))
        {
            Fail(error);
        }
        finally
        {
            drawing = false;
        }
        // No room for a frame: asked for again at the next tick, which comes on its own, or at once with no ticks to it.
        if (waits)
        {
            chained = chains && !stopped;
            if (chained)
                AskForNext();
            else if (pacer is { CurrentLimit: > 0 } limited)
                limited.Retry();
            return;
        }
        // The pacer's rate follows how long frames take. A frame slower than a tick asks for the next at once rather
        // than sleeping until the next; input still comes first, as WM_PAINT waits for the message queue to drain.
        // Unlocked, a frame drawn asks for the next at once, the pacer's ticks only starting them again after a pause.
        double took = Stopwatch.GetElapsedTime(start).TotalSeconds;
        // At a limit, the ticks start over from a frame asked for so: the next would follow it at once otherwise.
        if (drew && !chains)
            pacer?.FrameTook(took);
        bool limits = !chains && pacer is { CurrentLimit: > 0 };
        chained = !stopped && (chains && drew || pacer is { } p && (took >= (limits ? p.Target : p.Period) || blankWhileDrawing));
        if (chained && limits)
            pacer!.Restart();
        if (chained)
            AskForNext();
        else if (drew)
            RequestStreaming();
    }

    /// <summary>
    /// Brings in more of what's drawn, in the time a frame leaves before the next; whether there's more of it now. Given
    /// <see cref="StreamStep"/> at a time, so input is answered in between.
    /// </summary>
    public Func<ViewportRenderer, bool>? Streaming { get; set; }

    /// <summary>What <see cref="Streaming"/> takes at a time, in seconds, more or less.</summary>
    internal const double StreamStep = .0015;

    /// <summary>What has to be left before the next frame for the next step to begin, in seconds: a frame that waited for it would go out late.</summary>
    public Func<double>? StreamRoom { get; set; }

    private int streamingAsked;

    /// <summary>There's more to bring in: done at once, if the next frame is far enough away. From any thread.</summary>
    public void RequestStreaming()
    {
        if (Streaming is not null && !stopped && Interlocked.Exchange(ref streamingAsked, 1) == 0 && !PostMessageW(hwnd, StreamMessage, 0, 0))
            Volatile.Write(ref streamingAsked, 0);
    }

    // A step of what comes in, then another while there's time and more to do. Frames drawn one after another leave
    // none: they bring in their part themselves.
    private void StreamBetweenFrames()
    {
        Volatile.Write(ref streamingAsked, 0);
        if (stopped || drawing || frameDue || chained || Chains || renderer is not { } drawn || pacer is not { } paced || lastFrame == 0 || !IsEffectivelyVisible
            || paced.Left < (StreamRoom?.Invoke() ?? 0))
            return;
        // Nothing of this draws a frame: a paint that arrives meanwhile would, in the middle of it.
        drawing = true;
        bool more = false;
        try
        {
            more = Streaming?.Invoke(drawn) == true;
        }
        catch (Exception error) when (Rendering.GpuDevice.IsFailure(error))
        {
            Fail(error);
        }
        finally
        {
            drawing = false;
        }
        // A tick that came during it asked for no frame.
        if (blankWhileDrawing)
        {
            blankWhileDrawing = false;
            // Much later than the tick, the frame counts as one out of turn: the next would follow it at once otherwise.
            if (paced.CurrentLimit > 0 && paced.Left < paced.Target * .75)
                paced.Restart();
            frameDue = true;
            InvalidateRect(hwnd, 0, 0);
        }
        // From another thread, so that input waiting for this one comes first.
        else if (more)
            ThreadPool.UnsafeQueueUserWorkItem(static host => host.RequestStreaming(), this, preferLocal: false);
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(nint window, uint message, nint wParam, nint lParam);

    // Asks for the next frame as one ends. Windows gives a window its timers only when nothing is to be painted, so
    // frames asking for the next one after another left the app's timers (tooltips opening, among others) never
    // running. With one due, the ask comes from another thread, after this one has gone back for its messages: the
    // timer is next.
    private void AskForNext()
    {
        Volatile.Write(ref chainedAt, Stopwatch.GetTimestamp());
        if ((GetQueueStatus(QsTimer) >> 16 & QsTimer) != 0)
            ThreadPool.UnsafeQueueUserWorkItem(static window => InvalidateRect(window, 0, 0), hwnd, preferLocal: false);
        else
            InvalidateRect(hwnd, 0, 0);
    }

    private const uint QsTimer = 0x10;

    /// <summary>
    /// Moves the free camera by the keys held since the last frame, while the viewport has the keyboard: the key state
    /// is the UI thread's, current here as frames are drawn once its messages are handled.
    /// </summary>
    private void Fly(OrbitCamera camera)
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = flown == 0 ? 0 : Stopwatch.GetElapsedTime(flown, now).TotalSeconds;
        flown = now;
        // The look gathered since the last frame, turned once.
        if ((lookX, lookY) != (0, 0))
        {
            if (camera.Free)
                camera.Look(lookX * LookPerCount * LookScale, lookY * LookPerCount * LookScale);
            (lookX, lookY) = (0, 0);
        }
        float seconds = elapsed > Pause ? 0 : (float)Math.Min(elapsed, LongestFlight);
        // With Ctrl a key is a command, not a way to go.
        if (!camera.Free || GetFocus() != hwnd || seconds <= 0 || Held(0x11))
            return;
        float Axis(char plus, char minus) => (Flies(plus) ? 1 : 0) - (Flies(minus) ? 1 : 0);
        bool Flies(char key) => Held(key) && !Waits(key);
        float forward = Axis('W', 'S'), right = Axis('D', 'A'), up = Axis('E', 'Q');
        if (forward != 0 || right != 0 || up != 0)
        {
            camera.Fly(forward, right, up, seconds, Held(0x10) ? Boost : 1);
            flewAt = Hikari.MotionClock.Timestamp;
        }
    }

    private static bool Held(int key) => KeyHeld(key);

    /// <summary>Whether a key is down; tests have it their own way, not the keyboard's.</summary>
    internal static Func<int, bool> KeyHeld { get; set; } = key => GetKeyState(key) < 0;

    // A free camera's drag begins: raw motion from now, the pointer where it was pressed.
    private void BeginLook(nint window)
    {
        (looking, lookX, lookY, lookTravel, rawLook) = (true, 0, 0, 0, false);
        tapped = '\0';
        GetCursorPos(out pressedAt);
        // Foreground only; the mouse's usual messages still come.
        var device = new RawDevice { Page = 1, Usage = 2, Target = window };
        RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf<RawDevice>());
    }

    // Motion of the drag, raw or the pointer's: the pointer hides, kept in the view, once it's gone further than a click.
    private void AddLook(nint window, int dx, int dy)
    {
        (lookX, lookY) = (lookX + dx, lookY + dy);
        lookTravel += Math.Abs(dx) + Math.Abs(dy);
        if (pressMoved || lookTravel <= 3)
            return;
        pressMoved = true;
        pointerHidden = true;
        shownCursor = SetCursor(0);
        ConfineCursor(window);
    }

    // The drag ends (or is cut short): the pointer back where it was pressed, as it was.
    private void EndLook()
    {
        if (!looking)
            return;
        looking = false;
        bool wasHeld = held;
        held = false;
        var device = new RawDevice { Page = 1, Usage = 2, Flags = 1 };
        RegisterRawInputDevices(ref device, 1, (uint)Marshal.SizeOf<RawDevice>());
        if (pointerHidden)
        {
            pointerHidden = false;
            unsafe
            {
                ClipCursor(null);
            }
            SetCursorPos(pressedAt.X, pressedAt.Y);
            // The pointer it showed (the arrow, if it showed none), as nothing else puts it back.
            SetCursor(shownCursor != 0 ? shownCursor : LoadCursorW(0, 32512));
            shownCursor = 0;
        }
        if (wasHeld)
            LookHeldChanged?.Invoke();
    }

    private unsafe void ConfineCursor(nint window)
    {
        if (GetClientRect(window, out ClientRect rect) == 0)
            return;
        var start = new ScreenPoint { X = rect.Left, Y = rect.Top };
        var end = new ScreenPoint { X = rect.Right, Y = rect.Bottom };
        if (ClientToScreen(window, ref start) == 0 || ClientToScreen(window, ref end) == 0)
            return;
        var screen = new ClientRect { Left = start.X, Top = start.Y, Right = end.X, Bottom = end.Y };
        // With the look held, by its middle: away from what's over the view, which would have the clicks.
        if (held)
        {
            (int x, int y) = (start.X + (end.X - start.X) / 2, start.Y + (end.Y - start.Y) / 2);
            screen = new ClientRect
            {
                Left = Math.Max(screen.Left, x - HeldRoom), Top = Math.Max(screen.Top, y - HeldRoom),
                Right = Math.Min(screen.Right, x + HeldRoom), Bottom = Math.Min(screen.Bottom, y + HeldRoom),
            };
            SetCursorPos(x, y);
        }
        ClipCursor(&screen);
    }

    // A raw mouse packet's relative motion; false for none, or an absolute one (remote desktop, tablets).
    private static bool ReadMouseDelta(nint input, out int x, out int y)
    {
        x = y = 0;
        uint size = (uint)Marshal.SizeOf<RawPacket>();
        uint read = GetRawInputData(input, 0x10000003, out RawPacket packet, ref size, (uint)Marshal.SizeOf<RawHeader>());
        if (read != size || packet.Header.Type != 0 || (packet.Mouse.Flags & 1) != 0)
            return false;
        (x, y) = (packet.Mouse.X, packet.Mouse.Y);
        return true;
    }

    private void Stop()
    {
        EndLook();
        stopped = true;
        dragging = false;
        pacer?.Dispose();
        pacer = null;
        left = renderer?.Camera.Current ?? left;
        try
        {
            renderer?.Dispose();
        }
        catch (Exception error) when (Rendering.GpuDevice.IsFailure(error))
        {
            // A lost device can't let go of what it held; it goes with the device.
        }
        renderer = null;
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        // The GPU lets go of the window before it is destroyed.
        Stop();
        if (previousProcedure != 0)
            SetWindowLongPtrW(control.Handle, -4, previousProcedure);
        Hosts.Remove(control.Handle);
        previousProcedure = 0;
        hwnd = 0;
        base.DestroyNativeControlCore(control);
    }

    // Not started again in place: a lost device takes every viewport on it with it, and the message says to restart.
    private void Fail(Exception error)
    {
        Logger.Error(error, "The 3D view failed");
        if (Rendering.GpuDevice.IsLost(error) && error.Message != Rendering.GpuDevice.LostMessage)
        {
            renderer?.Gpu.Lose(error.Message);
            error = new InvalidOperationException(Rendering.GpuDevice.LostMessage, error);
        }
        Stop();
        // Never unwinding through the native window procedure.
        Dispatcher.UIThread.Post(() => Failed?.Invoke(error));
    }

    // A click's handlers read the renderer, whose device may have been lost meanwhile: that stops the view, with why,
    // rather than the app.
    private void Clicking(Action click)
    {
        try
        {
            click();
        }
        catch (Exception error) when (Rendering.GpuDevice.IsFailure(error))
        {
            if (!stopped)
                Fail(error);
        }
    }

    [UnmanagedCallersOnly]
    private static nint WindowProcedure(nint window, uint message, nuint wParam, nint lParam)
    {
        if (!Hosts.TryGetValue(window, out ViewportHost? host))
            return DefWindowProcW(window, message, wParam, lParam);
        try
        {
            if (host.Handle(window, message, wParam, lParam) is { } handled)
                return handled;
        }
        catch (Exception error) when (Rendering.GpuDevice.IsFailure(error) || error is ArgumentOutOfRangeException)
        {
            host.Fail(error);
        }
        return host.previousProcedure != 0
            ? CallWindowProcW(host.previousProcedure, window, message, wParam, lParam)
            : DefWindowProcW(window, message, wParam, lParam);
    }

    private const uint Paint = 0x000F;
    // The app's own, to this window: more may be brought in before the next frame.
    private const uint StreamMessage = 0x8000 + 0x48;
    private const uint MouseMove = 0x0200;
    private const uint LeftDown = 0x0201;
    private const uint LeftUp = 0x0202;
    private const uint RightDown = 0x0204;
    private const uint RightUp = 0x0205;
    private const uint Wheel = 0x020A;
    private const uint KeyPressed = 0x0100;
    private const uint KeyReleased = 0x0101;
    private const uint SystemKeyPressed = 0x0104;
    private const uint CaptureChanged = 0x0215;
    private const uint RawInput = 0x00FF;
    private const uint SetCursorMessage = 0x0020;
    private const uint KillFocus = 0x0008;
    private const uint CancelMode = 0x001F;

    // Whether Ctrl or Shift was down as a mouse message was sent.
    private static bool Adds(nuint wParam) => ((uint)wParam & 0x000C) != 0;

    /// <summary>Handles a message, or returns null to leave it to the window's own procedure.</summary>
    private nint? Handle(nint window, uint message, nuint wParam, nint lParam)
    {
        if (message == StreamMessage)
        {
            StreamBetweenFrames();
            return 0;
        }
        if (message == Paint && renderer is not null && !stopped)
        {
            // Validated first, so a failing frame can't repaint forever. A paint arriving while a frame is drawn
            // (blocking waits pump messages) is left to that frame, which asks for the next when it ends.
            ValidateRect(window, 0);
            if (!drawing)
                Draw();
            return 0;
        }
        if (renderer is not { } r || stopped)
            return null;
        switch (message)
        {
            // The look held: the mouse turns the camera, and a press is on what's in the view's middle.
            case MouseMove when held:
                (int awayX, int awayY) = (Point(lParam).X - Middle.X, Point(lParam).Y - Middle.Y);
                int away = Math.Max(Math.Abs(awayX), Math.Abs(awayY));
                // As in a drag, the pointer's own motion only where no raw one comes; one from before it was hidden isn't.
                if (!rawLook && away <= HeldRoom)
                    AddLook(window, awayX * 2, awayY * 2);
                if (away > (rawLook ? HeldRoom / 2 : 0) && window != 0)
                    ConfineCursor(window);
                return 0;
            case LeftDown or RightDown when held:
                heldPress = 0;
                if (message == LeftDown && !Adds(wParam) && HandlePressed?.Invoke(Middle.X, Middle.Y) == true)
                    (handleDragging, handleAt, handleCamera) = (true, Middle, r.Camera.Current);
                else
                    heldPress = message;
                return 0;
            case LeftUp or RightUp when held:
                if (message == LeftUp && handleDragging)
                    ReleaseHandle();
                else if (heldPress == (message == LeftUp ? LeftDown : RightDown))
                {
                    (int middleX, int middleY) = Middle;
                    bool menu = message == RightUp, more = Adds(wParam);
                    Dispatcher.UIThread.Post(() => Clicking(() => PixelClicked?.Invoke(middleX, middleY, menu, more)));
                }
                heldPress = 0;
                return 0;
            // A press on something of the view's own (the world's gizmo), before the camera takes it; not one that adds to
            // what's picked, which can be behind it.
            case LeftDown when !Adds(wParam) && HandlePressed is { } pressed && Point(lParam) is var (handleX, handleY) && pressed(handleX, handleY):
                (handleDragging, handleAt, handleCamera) = (true, (handleX, handleY), r.Camera.Current);
                SetFocus(window);
                SetCapture(window);
                return 0;
            case MouseMove when handleDragging:
                handleAt = Point(lParam);
                HandleDragged?.Invoke(handleAt.X, handleAt.Y);
                return 0;
            // The click that gives the camera the mouse is no more than that.
            case LeftDown when lookAlways && r.Camera.Free:
                HoldLook();
                return 0;
            case LeftUp when handleDragging:
                handleDragging = false;
                ReleaseCapture();
                HandleReleased?.Invoke();
                return 0;
            case LeftDown:
            case RightDown when r.Camera.Free:
                (mouseX, mouseY) = Point(lParam);
                (pressX, pressY, pressMoved) = (mouseX, mouseY, false);
                dragging = true;
                SetFocus(window);
                SetCapture(window);
                if (r.Camera.Free)
                    BeginLook(window);
                return 0;
            case RawInput when looking:
                if (ReadMouseDelta(lParam, out int rawX, out int rawY))
                {
                    rawLook = true;
                    if ((rawX, rawY) != (0, 0))
                        AddLook(window, rawX, rawY);
                }
                // Raw input wants the default handling, which frees its packet.
                return DefWindowProcW(window, message, wParam, lParam);
            case SetCursorMessage when pointerHidden:
                SetCursor(0);
                return 1;
            case MouseMove when dragging:
                (int x, int y) = Point(lParam);
                if (looking)
                {
                    // Raw motion turns the camera; the pointer's only where none comes (2 counts a pixel, as before).
                    if (!rawLook)
                        AddLook(window, (x - mouseX) * 2, (y - mouseY) * 2);
                }
                else
                {
                    pressMoved |= Math.Abs(x - pressX) + Math.Abs(y - pressY) > 3;
                    r.Camera.Orbit(x - mouseX, y - mouseY);
                }
                (mouseX, mouseY) = (x, y);
                return 0;
            case LeftUp:
            case RightUp when dragging:
                if (dragging && !pressMoved)
                {
                    (int clickX, int clickY) = Point(lParam);
                    bool right = message == RightUp, adds = Adds(wParam);
                    if (!right)
                    {
                        (System.Numerics.Vector3 from, System.Numerics.Vector3 direction) = r.Camera.Ray(clickX, clickY, surfaceWidth, surfaceHeight);
                        Dispatcher.UIThread.Post(() => Clicking(() => Clicked?.Invoke(from, direction)));
                    }
                    Dispatcher.UIThread.Post(() => Clicking(() => PixelClicked?.Invoke(clickX, clickY, right, adds)));
                }
                dragging = false;
                EndLook();
                ReleaseCapture();
                return 0;
            case CaptureChanged:
            case KillFocus:
            case CancelMode:
                tapped = '\0';
                dragging = false;
                EndLook();
                ReleaseHandle();
                return null;
            case MouseMove when !dragging:
                (int overX, int overY) = Point(lParam);
                PointerMoved?.Invoke(overX, overY);
                return null;
            case Wheel when WheelTurned?.Invoke((short)((wParam >> 16) & 0xffff) / 120f) == true:
                return 0;
            case Wheel when r.Camera.Free:
                r.Camera.Accelerate((short)((wParam >> 16) & 0xffff) / 120f);
                float speed = r.Camera.Speed;
                Dispatcher.UIThread.Post(() => SpeedChanged?.Invoke(speed));
                return 0;
            case Wheel:
                r.Camera.Zoom((short)((wParam >> 16) & 0xffff) / 120f);
                return 0;
            case KeyPressed when wParam == 0x75:
                Dispatcher.UIThread.Post(() => KeyForwarded?.Invoke("F6"));
                return 0;
            case KeyPressed when (uint)wParam is 0x21 or 0x22 or 0x08:
                string paging = (uint)wParam switch { 0x21 => "PageUp", 0x22 => "PageDown", _ => "Back" };
                Dispatcher.UIThread.Post(() => KeyForwarded?.Invoke(paging));
                return 0;
            case SystemKeyPressed when (uint)wParam is 0x25 or 0x27:
                string arrow = (uint)wParam == 0x25 ? "Alt+Left" : "Alt+Right";
                Dispatcher.UIThread.Post(() => KeyForwarded?.Invoke(arrow));
                return 0;
            case KeyPressed when wParam == 0x1B:
                Dispatcher.UIThread.Post(() => EscapePressed?.Invoke());
                return 0;
            case KeyPressed when wParam == 0x20 && ((long)lParam & 1 << 30) == 0:
                Dispatcher.UIThread.Post(() => ShortcutPressed?.Invoke(' '));
                return 0;
            case KeyPressed when wParam == 0x2E:
                Dispatcher.UIThread.Post(() => DeletePressed?.Invoke());
                return 0;
            case KeyPressed when (uint)wParam is >= 0x41 and <= 0x5A && GetKeyState(0x11) < 0 && GetKeyState(0x12) >= 0:
                char command = (char)wParam;
                bool shift = GetKeyState(0x10) < 0;
                Dispatcher.UIThread.Post(() => CommandPressed?.Invoke(command, shift));
                return 0;
            case KeyPressed when (uint)wParam is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A && GetKeyState(0x11) >= 0 && GetKeyState(0x12) >= 0:
                char key = (char)wParam;
                // One held down repeats; it's a shortcut once.
                if (((long)lParam & 1 << 30) != 0)
                    return 0;
                if (ToolKeys && Flies(wParam))
                {
                    // Dragging to look round, hurrying or on the move, it can only be to fly, and does at once.
                    tapped = key is 'W' or 'S' && (held || !looking) && !Held(0x10) && !JustFlew && !WithAnother(key) ? key : '\0';
                    tappedAt = Hikari.MotionClock.Timestamp;
                }
                else
                    Dispatcher.UIThread.Post(() => ShortcutPressed?.Invoke(key));
                return 0;
            case KeyReleased when tapped != 0 && wParam == tapped:
                char tap = tapped;
                bool flew = !Waits(tap);
                tapped = '\0';
                // With another still down it was a touch of the way it flies.
                if (!flew && !WithAnother(tap))
                    Dispatcher.UIThread.Post(() => ShortcutPressed?.Invoke(tap));
                return 0;
        }
        return null;
    }

    // Client coordinates in physical pixels, as the swap chain has them.
    private static (int X, int Y) Point(nint lParam) => ((short)((long)lParam & 0xffff), (short)(((long)lParam >> 16) & 0xffff));

    [StructLayout(LayoutKind.Sequential)]
    private struct ClientRect
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetWindowLongPtrW(nint hwnd, int index, nint value);

    [LibraryImport("user32.dll")]
    private static partial nint CallWindowProcW(nint procedure, nint hwnd, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint DefWindowProcW(nint hwnd, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial short GetKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial int GetClientRect(nint hwnd, out ClientRect rect);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandleW(string? name);

    [LibraryImport("user32.dll")]
    private static partial int InvalidateRect(nint hwnd, nint rect, int erase);

    [LibraryImport("user32.dll")]
    private static partial uint GetQueueStatus(uint flags);

    [LibraryImport("user32.dll")]
    private static partial int ValidateRect(nint hwnd, nint rect);

    [LibraryImport("user32.dll")]
    private static partial nint SetFocus(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    private static partial nint SetCapture(nint hwnd);

    [LibraryImport("user32.dll")]
    private static partial int ReleaseCapture();

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawDevice
    {
        public ushort Page, Usage;
        public uint Flags;
        public nint Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawHeader
    {
        public uint Type, Size;
        public nint Device, WParam;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct RawMouse
    {
        [FieldOffset(0)]
        public ushort Flags;

        [FieldOffset(12)]
        public int X;

        [FieldOffset(16)]
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawPacket
    {
        public RawHeader Header;
        public RawMouse Mouse;
    }

    [LibraryImport("user32.dll")]
    private static partial int RegisterRawInputDevices(ref RawDevice devices, uint count, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(nint input, uint command, out RawPacket data, ref uint size, uint headerSize);

    [LibraryImport("user32.dll")]
    private static unsafe partial int ClipCursor(ClientRect* rect);

    [LibraryImport("user32.dll")]
    private static partial int ClientToScreen(nint hwnd, ref ScreenPoint point);

    [LibraryImport("user32.dll")]
    private static partial int GetCursorPos(out ScreenPoint point);

    [LibraryImport("user32.dll")]
    private static partial int SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial nint SetCursor(nint cursor);

    [LibraryImport("user32.dll")]
    private static partial nint LoadCursorW(nint instance, nint name);
}
