using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
#if UNITY_EDITOR
using UnityEditor;
#endif

public sealed class HandTrackingController : MonoBehaviour
{
    private const string Prefs = "TileVerse.HandTracking.";
    private const int InputMaxAgeMs = 250;

    [Serializable]
    public sealed class CameraOption
    {
        public string id;
        public string name;
        public CameraOption(string id, string name) { this.id = id; this.name = name; }
    }

    [Serializable]
    internal struct CameraResolution
    {
        public int width, height;
    }

    [Serializable]
    private sealed class CameraCommand
    {
        public string id, facing;
        public int width, height, fps, revision;
    }

    [Serializable]
    internal sealed class Message
    {
        public string kind;
        public string text;
        public long utcMs;
        public float x;
        public float y;
        public float scroll;
        public int clicks;
        public bool tracking;
        public bool pinch;
        public bool paused;
        public bool error;
        public CameraOption[] cameras;
        public bool cameraReady;
        public string cameraStage;
        public string cameraError;
        public string cameraName;
        public int cameraWidth;
        public int cameraHeight;
        public int cameraFps;
        public int cameraRevision;
        public string cameraNotice;
        public CameraResolution[] cameraModes;
        public string jpeg;
        public bool modelReady;
        public string modelError;
        public int modelFps;
    }

    public static bool Supported => Application.platform == RuntimePlatform.WindowsPlayer ||
                                    Application.platform == RuntimePlatform.WindowsEditor;
    public bool TrackingEnabled { get; private set; }
    public int Model { get; private set; }
    public int Hand { get; private set; }
    public string CameraId { get; private set; }
    internal bool RearCamera { get; private set; }
    internal Vector2Int CameraSize => new(PlayerPrefs.GetInt(CameraModeKey + ".Width"), PlayerPrefs.GetInt(CameraModeKey + ".Height"));
    internal int RequestedCameraFps => PlayerPrefs.GetInt(CameraModeKey + ".Fps");
    internal Texture2D CameraPreview { get; private set; }
    public string Status { get; private set; }
    public bool GestureCursor { get; private set; }
    internal bool GesturePaused { get; private set; }
    internal bool StatusIsError { get; private set; }
    internal string ModelStage { get; private set; } = "Подготовка модели";
    internal Message Diagnostics { get; private set; } = new();
    public event Action Changed;
    internal event Action PreviewChanged;

    private string Facing => RearCamera ? "back" : "front";
    private string CameraModeKey => Prefs + "Capture." + (CameraId == "phone" ? "phone." + Facing : "webcam." + CameraId);

    private readonly Queue<Message> pointerInput = new();
    private CameraOption[] cameras = Array.Empty<CameraOption>();
    private WindowsHandTrackingWorker worker;
    private bool stopping;
    private bool startRequested;
    private bool focused;
    private bool tracking;
    private bool workerReportedError;
    private int cameraRevision;
    private bool cameraChanging;
    private bool previewVisible;
    private float nextPreviewRequest;
    private float stopDeadline;
    private long focusTime;
    private Mouse pointer;
    private HandCursorView cursor;
    private bool pinch;
    private HandCursorIcon pulseIcon;
    private float pulseEnd;
    private Vector2 position = new(0.5f, 0.5f);
    private Vector2 sentPosition;
    private bool pressed;
    private bool sentPressed;
    private bool clickPressed;
    private int clicksRemaining;
    private long clickTime;
    private long lastClickTime;
    private Vector2 lastClickPosition;
    private PuzzleGameController game;

    private void Awake()
    {
        game = GetComponent<PuzzleGameController>();
        TrackingEnabled = PlayerPrefs.GetInt(Prefs + "Enabled", 1) != 0;
        GestureCursor = PlayerPrefs.GetInt(Prefs + "GestureCursor", 0) != 0;
        Model = Mathf.Clamp(PlayerPrefs.GetInt(Prefs + "Model", 0), 0, 1);
        Hand = Mathf.Clamp(PlayerPrefs.GetInt(Prefs + "Hand", 0), 0, 1);
        CameraId = PlayerPrefs.GetString(Prefs + "Camera", "");
        RearCamera = PlayerPrefs.GetInt(Prefs + "RearCamera") != 0;
        Status = TrackingEnabled ? "Подключение камеры…" : "Управление рукой выключено";
        focused = Application.isFocused;
    }

    private void Start()
    {
        if (Application.isBatchMode) return;
        if (EventSystem.current != null && EventSystem.current.TryGetComponent<InputSystemUIInputModule>(out var module))
            module.pointerBehavior = UIPointerBehavior.AllPointersAsIs;
        startRequested = TrackingEnabled;
    }

    private void OnEnable()
    {
        startRequested = TrackingEnabled && !Application.isBatchMode;
#if UNITY_EDITOR
        EditorApplication.playModeStateChanged += OnEditorPlayModeChanged;
        AssemblyReloadEvents.beforeAssemblyReload += Shutdown;
#endif
    }

    private void OnDisable()
    {
#if UNITY_EDITOR
        EditorApplication.playModeStateChanged -= OnEditorPlayModeChanged;
        AssemblyReloadEvents.beforeAssemblyReload -= Shutdown;
#endif
        Shutdown();
    }

#if UNITY_EDITOR
    private void OnEditorPlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingPlayMode) Shutdown();
    }
#endif

    public List<CameraOption> CameraOptions()
    {
        var options = new List<CameraOption> { new("", "Веб-камера · авто") };
        options.AddRange(cameras);
        options.Add(new CameraOption("phone", "Android по USB"));
        if (!options.Exists(camera => camera.id == CameraId))
            options.Add(new CameraOption(CameraId, "Сохранённая камера"));
        return options;
    }

    public void SetTrackingEnabled(bool value)
    {
        TrackingEnabled = value;
        PlayerPrefs.SetInt(Prefs + "Enabled", value ? 1 : 0);
        Restart();
    }

    public void SetModel(int model)
    {
        Model = Mathf.Clamp(model, 0, 1);
        PlayerPrefs.SetInt(Prefs + "Model", Model);
        Restart();
    }

    public void SetHand(int hand)
    {
        Hand = Mathf.Clamp(hand, 0, 1);
        PlayerPrefs.SetInt(Prefs + "Hand", Hand);
        Restart();
    }

    public void SetCamera(string id)
    {
        if (CameraId == id) return;
        CameraId = id;
        PlayerPrefs.SetString(Prefs + "Camera", id);
        Reconnect();
    }

    internal void SetCameraFacing(int facing)
    {
        if (RearCamera == (facing == 1)) return;
        RearCamera = facing == 1;
        PlayerPrefs.SetInt(Prefs + "RearCamera", facing);
        Reconnect();
    }

    internal void SetCameraMode(Vector2Int size, int fps)
    {
        if (CameraSize == size && RequestedCameraFps == fps) return;
        PlayerPrefs.SetInt(CameraModeKey + ".Width", size.x);
        PlayerPrefs.SetInt(CameraModeKey + ".Height", size.y);
        PlayerPrefs.SetInt(CameraModeKey + ".Fps", fps);
        Reconnect();
    }

    public void SetGestureCursor(bool showGestures)
    {
        GestureCursor = showGestures;
        PlayerPrefs.SetInt(Prefs + "GestureCursor", showGestures ? 1 : 0);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    public void Reconnect()
    {
        if (worker == null || stopping || worker.HasExited || !TrackingEnabled)
        {
            Restart();
            return;
        }

        PlayerPrefs.Save();
        var size = CameraSize;
        var command = new CameraCommand { id = CameraId, facing = Facing, width = size.x, height = size.y,
            fps = RequestedCameraFps, revision = ++cameraRevision };
        SendCommand("camera " + JsonUtility.ToJson(command));
        cameraChanging = true;
        tracking = false;
        ResetPointer();
        ClearCameraPreview();
        var previous = Diagnostics;
        Diagnostics = new Message { modelReady = previous.modelReady, modelError = previous.modelError };
        GesturePaused = false;
        SetStatus(CameraId == "phone" ? "Подключение телефона…" : "Подключение камеры…");
    }

    private void Restart()
    {
        PlayerPrefs.Save();
        startRequested = TrackingEnabled && !Application.isBatchMode;
        StopWorker();
        ClearCameraPreview();
        Diagnostics = new Message();
        GesturePaused = StatusIsError = false;
        ModelStage = "Подготовка модели";
        Status = TrackingEnabled ? "Подключение камеры…" : "Управление рукой выключено";
        Changed?.Invoke();
    }

    private void Update()
    {
        if (worker != null && stopping)
        {
            if (Time.realtimeSinceStartup >= stopDeadline) TerminateWorker();
            if (worker.HasExited) DisposeWorker();
            return;
        }

        if (worker == null && startRequested)
        {
            startRequested = false;
            StartWorker();
        }
        if (worker == null) return;

        while (worker.Errors.TryDequeue(out var diagnostic))
            if (!string.IsNullOrEmpty(diagnostic)) Debug.Log("[Hand Tracking] " + diagnostic);
        while (worker.Output.TryDequeue(out var line))
        {
            Message message;
            try { message = JsonUtility.FromJson<Message>(line); }
            catch (ArgumentException) { continue; }
            if (message == null) continue;
            switch (message.kind)
            {
                case "status":
                    if (message.cameraRevision != cameraRevision) break;
                    tracking = message.tracking && focused;
                    if (!tracking) ResetPointer();
                    pinch = message.pinch;
                    GesturePaused = message.paused;
                    workerReportedError = message.error;
                    if (message.error && Status != message.text) Debug.LogWarning("[Hand Tracking] " + message.text);
                    SetStatus(message.text, message.error);
                    break;
                case "diagnostics":
                    if (message.cameraRevision != cameraRevision) break;
                    Diagnostics = message;
                    if (message.cameraReady) cameraChanging = false;
                    if (!message.cameraReady) ClearCameraPreview();
                    Changed?.Invoke();
                    break;
                case "previewFrame":
                    if (message.cameraRevision == cameraRevision && previewVisible) LoadCameraPreview(message.jpeg);
                    break;
                case "modelProgress":
                    ModelStage = message.text;
                    Changed?.Invoke();
                    break;
                case "cameras":
                    cameras = message.cameras ?? Array.Empty<CameraOption>();
                    Changed?.Invoke();
                    break;
                case "cancel":
                    ResetPointer();
                    break;
                case "move":
                case "down":
                case "up":
                case "click":
                case "scroll":
                    if (focused && !cameraChanging && message.utcMs >= focusTime) pointerInput.Enqueue(message);
                    break;
            }
        }
        if (worker.HasExited)
        {
            ResetPointer();
            DisposeWorker();
            Diagnostics.cameraReady = false;
            if (!workerReportedError) SetStatus("Модуль управления рукой завершился", true);
            else Changed?.Invoke();
            return;
        }
        if (previewVisible && Diagnostics.cameraReady && Time.realtimeSinceStartup >= nextPreviewRequest)
        {
            nextPreviewRequest = Time.realtimeSinceStartup + 1f;
            SendCommand("preview");
        }
        UpdatePointer();
    }

    private void StartWorker()
    {
        workerReportedError = false;
        cameraRevision = 0;
        cameraChanging = false;
        var runtime = Path.GetFullPath(Application.isEditor
            ? Path.Combine(Application.dataPath, "../HandTracking/Runtime")
            : Path.Combine(Application.streamingAssetsPath, "HandTracking"));
        var exe = Path.Combine(runtime, "TileVerse.HandTracking", "TileVerse.HandTracking.exe");
        if (!File.Exists(exe))
        {
            SetStatus("Модуль управления рукой не найден", true);
            return;
        }

        var size = CameraSize;
        var arguments = "--model " + (Model == 1 ? "hamer" : "mediapipe") +
                        " --handedness " + (Hand == 1 ? "left" : "right") +
                        " --runtime " + Quote(runtime) +
                        " --state " + Quote(Path.Combine(Application.persistentDataPath, "HandTracking")) +
                        " --camera " + Quote(CameraId) + " --facing " + Facing +
                        $" --width {size.x} --height {size.y} --fps {RequestedCameraFps}";
        try
        {
            worker = new WindowsHandTrackingWorker(exe, arguments);
            if (!focused) SendCommand("blur");
        }
        catch (Exception error)
        {
            Debug.LogWarning(error.Message);
            SetStatus("Не удалось запустить управление рукой", true);
        }
    }

    private static string Quote(string value) =>
        "\"" + value.TrimEnd('\\').Replace("\"", "\\\"") + "\"";

    private void SetStatus(string value, bool error = false)
    {
        Status = value;
        StatusIsError = error;
        Changed?.Invoke();
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        focused = hasFocus;
        focusTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        if (!hasFocus) ResetPointer();
        SendCommand(hasFocus ? "focus" : "blur");
    }

    private void SendCommand(string command) => worker?.Send(command);

    internal void SetPreviewVisible(bool visible)
    {
        if (previewVisible == visible) return;
        previewVisible = visible;
        if (!visible) ClearCameraPreview();
        else nextPreviewRequest = 0f;
    }

    private void LoadCameraPreview(string jpeg)
    {
        nextPreviewRequest = Time.realtimeSinceStartup + .12f;
        if (string.IsNullOrEmpty(jpeg))
        {
            ClearCameraPreview();
            return;
        }
        byte[] bytes;
        try { bytes = Convert.FromBase64String(jpeg); }
        catch (FormatException) { return; }
        if (CameraPreview == null)
            CameraPreview = new Texture2D(2, 2, TextureFormat.RGB24, false) { wrapMode = TextureWrapMode.Clamp };
        if (ImageConversion.LoadImage(CameraPreview, bytes)) PreviewChanged?.Invoke();
    }

    private void ClearCameraPreview()
    {
        if (CameraPreview == null) return;
        Destroy(CameraPreview);
        CameraPreview = null;
        PreviewChanged?.Invoke();
    }

    private void StopWorker()
    {
        tracking = false;
        if (worker != null && !stopping)
        {
            SendCommand("stop");
            stopping = true;
            stopDeadline = Time.realtimeSinceStartup + 2f;
        }
        ResetPointer();
    }

    private void TerminateWorker() => worker.Terminate();

    private void DisposeWorker()
    {
        worker.Dispose();
        worker = null;
        stopping = false;
        ClearCameraPreview();
    }

    private void UpdatePointer()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var scroll = 0f;
        if (clickPressed)
        {
            pressed = false;
            clickPressed = false;
        }
        else if (clicksRemaining > 0 && now - clickTime <= InputMaxAgeMs)
        {
            BeginClick();
        }
        else
        {
            clicksRemaining = 0;
            while (pointerInput.Count > 0)
            {
                var message = pointerInput.Dequeue();
                if (now - message.utcMs > InputMaxAgeMs && message.kind != "up") continue;
                position = new Vector2(Mathf.Clamp01(message.x), Mathf.Clamp01(message.y));
                if (message.kind == "move") continue;
                if (message.kind == "scroll")
                {
                    scroll += message.scroll;
                    ShowGesture(message.scroll > 0f ? HandCursorIcon.ScrollUp : HandCursorIcon.ScrollDown, .18f);
                    continue;
                }
                if (message.kind == "click")
                {
                    clickTime = message.utcMs;
                    clicksRemaining = message.clicks;
                    var doubleClick = message.clicks > 1 || (lastClickTime > 0 &&
                        message.utcMs - lastClickTime <= 500 && (position - lastClickPosition).sqrMagnitude <= .000144f);
                    lastClickTime = doubleClick ? 0 : message.utcMs;
                    lastClickPosition = position;
                    ShowGesture(doubleClick ? HandCursorIcon.DoubleClick : HandCursorIcon.Click, .26f);
                    BeginClick();
                }
                else
                {
                    pressed = message.kind == "down";
                    if (pressed) lastClickTime = 0;
                }
                break;
            }
        }
        if (!tracking || !focused) return;
        var hasInputPosition = pointer != null;
        if (pointer == null) pointer = InputSystem.AddDevice<Mouse>("TileVerseHand");
        var screenPosition = Vector2.Scale(position, new Vector2(Screen.width - 1, Screen.height - 1));
        if (screenPosition != sentPosition || pressed != sentPressed || scroll != 0f)
        {
            var state = new MouseState { position = screenPosition, scroll = Vector2.up * (scroll * 120f) };
            InputSystem.QueueStateEvent(pointer, state.WithButton(MouseButton.Left, pressed));
            sentPosition = screenPosition;
            sentPressed = pressed;
        }
        if (!hasInputPosition) return;
        cursor ??= new HandCursorView();
        cursor.Show(pointer.position.ReadValue(), GestureCursor, CurrentIcon());
    }

    private HandCursorIcon CurrentIcon()
    {
        if (pressed && !clickPressed) return HandCursorIcon.Grab;
        if (Time.unscaledTime < pulseEnd) return pulseIcon;
        return pinch ? HandCursorIcon.Pinch : HandCursorIcon.Hover;
    }

    private void ShowGesture(HandCursorIcon icon, float seconds)
    {
        pulseIcon = icon;
        pulseEnd = Time.unscaledTime + seconds;
    }

    private void BeginClick()
    {
        clicksRemaining--;
        pressed = clickPressed = true;
    }

    private void ResetPointer()
    {
        if (pointer != null)
        {
            if (game != null) game.CancelPointer(pointer.deviceId);
            if (pointer.added) InputSystem.RemoveDevice(pointer);
            pointer = null;
        }
        cursor?.Hide();
        pointerInput.Clear();
        pressed = sentPressed = clickPressed = false;
        pinch = false;
        pulseEnd = 0f;
        lastClickTime = 0;
        clicksRemaining = 0;
        sentPosition = Vector2.negativeInfinity;
    }

    private void Shutdown()
    {
        startRequested = false;
        tracking = false;
        try
        {
            if (worker == null) return;
            if (!stopping) SendCommand("stop");
            if (!worker.WaitForExit(750)) TerminateWorker();
        }
        finally
        {
            if (worker != null) DisposeWorker();
            ResetPointer();
        }
    }

    private void OnApplicationQuit() => Shutdown();

    private void OnDestroy()
    {
        Shutdown();
        cursor?.Destroy();
    }
}
