"""Headless reHand entry point for the TileVerse Windows player."""
import argparse
import base64
import json
import os
import queue
import sys
import threading
import time
from pathlib import Path


SIZE = 4096
HAMER_STAGES = {
    "libraries": "Загрузка библиотек и весов",
    "cuda": "Инициализация NVIDIA CUDA",
    "warmup": "Прогрев модели",
    "graph": "Подготовка графа CUDA",
}


class Protocol:
    def __init__(self):
        self.output = sys.stdout
        self.output.reconfigure(encoding="utf-8")
        self.lock = threading.Lock()
        sys.stdout = sys.stderr

    def send(self, kind, **fields):
        message = dict(kind=kind, utcMs=time.time_ns() // 1_000_000, **fields)
        with self.lock:
            try:
                print(json.dumps(message, allow_nan=False), file=self.output, flush=True)
            except OSError:
                pass


def make_pointer(protocol):
    from rehand.hand.cursor import ScreenRect
    from rehand.virtual_mouse import VirtualMouse

    class GamePointer(VirtualMouse):
        def emit(self, kind, **fields):
            x, y = self.position()
            protocol.send(kind, x=x / (SIZE - 1), y=1 - y / (SIZE - 1), **fields)
            return True

        def move_to(self, x, y):
            if (x, y) == self.position():
                return True
            super().move_to(x, y)
            return self.emit("move")

        def left_down(self):
            super().left_down()
            return self.emit("down")

        def left_up(self):
            if not self.left_pressed:
                return True
            super().left_up()
            return self.emit("up")

        def release_all(self):
            if not self.left_pressed:
                return True
            super().left_up()
            return self.emit("cancel")

        def click(self):
            return self.emit("click", clicks=1)

        def double_click(self):
            return self.emit("click", clicks=2)

        def scroll(self, steps):
            return self.emit("scroll", scroll=steps)

    screen = ScreenRect(0, 0, SIZE, SIZE)
    return screen, GamePointer(screen)


def load_model(args, protocol, stop):
    if args.model == "mediapipe":
        from rehand.hand.landmarker import AsyncHandLandmarker

        return AsyncHandLandmarker(adaptive_region=True)

    from tools.hamer_live_adapter import HamerLandmarker

    root = args.runtime / "reHand-HaMeR"
    data = root / "data"
    config = dict(
        python=str(root / "runtime/python/python.exe"),
        vendor=str(root / "runtime/vendor"),
        weights=str(data / "hamer.ckpt"),
        model_config=str(data / "model-config.yaml"),
        mano=str(data / "mano"),
        mean=str(data / "mano_mean_params.npz"),
        worker=str(root / "worker/hamer_worker.py"),
        precision="backbone_fp16", preprocessing="opencv",
        fast_init=True, sdpa=True, cuda_graph=True,
    )
    config_path = args.state / "hamer-runtime.json"
    config_path.write_text(json.dumps(config), encoding="utf-8")

    def show_progress(update):
        label = HAMER_STAGES.get(update.get("stage"))
        if label:
            protocol.send("modelProgress", text=label)

    return HamerLandmarker(
        config_path, args.state / "hamer-worker.log",
        right=args.handedness == "right", cancel_event=stop,
        startup_callback=show_progress,
    )


def check_image(args, protocol, stop):
    import cv2
    import numpy as np

    image = cv2.imdecode(np.fromfile(args.check_image, np.uint8), cv2.IMREAD_COLOR)
    if image is None:
        raise ValueError("Не удалось прочитать проверочный кадр")
    model = load_model(args, protocol, stop)
    try:
        model.submit(image, time.perf_counter())
        deadline = time.perf_counter() + 10
        while time.perf_counter() < deadline:
            packet = model.latest()
            if packet is not None:
                if not packet.hands or len(packet.hands[0].landmarks.landmark) != 21:
                    raise RuntimeError("Модель не вернула 21 точку кисти")
                protocol.send("checked", text=args.model, points=21)
                return
            time.sleep(.01)
        raise TimeoutError("Модель не обработала проверочный кадр")
    finally:
        model.close()
        model.wait_closed(5)


def camera_settings(camera, facing, width, height, fps):
    phone = camera == 'phone'
    size = (width, height) if width and height else None
    return dict(source='scrcpy' if phone else 'camera', camera_id='' if phone else camera,
                facing=facing, resolution=None if phone else size, phone_resolution=size if phone else None,
                camera_fps=0 if phone else fps, phone_fps=fps if phone else 0)


def preview_jpeg(frame):
    if frame is None:
        return ''
    import cv2

    height, width = frame.shape[:2]
    scale = min(1, 480 / width, 320 / height)
    if scale < 1:
        frame = cv2.resize(frame, (max(1, round(width * scale)), max(1, round(height * scale))),
                           interpolation=cv2.INTER_AREA)
    success, encoded = cv2.imencode('.jpg', frame, [cv2.IMWRITE_JPEG_QUALITY, 68])
    return base64.b64encode(encoded.tobytes()).decode('ascii') if success else ''


def run(args, protocol, stop):
    protocol.send("modelProgress", text="Подготовка распознавания")
    from rehand.application import ApplicationService
    from rehand.settings import Settings, SettingsStore

    focused = threading.Event()
    focused.set()
    preview_requested = threading.Event()
    camera_changes = queue.SimpleQueue()
    sys.stdin.reconfigure(encoding='utf-8', errors='replace')

    def read_commands():
        for line in sys.stdin:
            command = line.strip()
            if command == "focus":
                focused.set()
            elif command == "blur":
                focused.clear()
            elif command == 'preview':
                preview_requested.set()
            elif command.startswith('camera '):
                try:
                    data = json.loads(command[7:])
                    change = camera_settings(data['id'], data['facing'], data['width'], data['height'], data['fps'])
                    camera_changes.put((data['revision'], change))
                except (TypeError, KeyError, ValueError):
                    continue
            elif command == "stop":
                break
        stop.set()

    class LaunchSettings(SettingsStore):
        def load(self):
            return Settings.from_dict(camera_settings(args.camera, args.facing, args.width, args.height, args.fps))

        def save(self, settings):
            pass

    screen, pointer = make_pointer(protocol)
    service = ApplicationService(
        screen, pointer, store=LaunchSettings(args.state / "settings.json"),
        model_factory=lambda: load_model(args, protocol, stop),
        visible_contact=args.model == "hamer",
    )
    status = cameras = diagnostics = None
    next_diagnostics = 0.0
    allow_input = False
    revision = 0
    try:
        threading.Thread(target=read_commands, daemon=True).start()
        service.start()
        if args.camera == "phone":
            service.catalog.refresh()
        while not stop.wait(.03):
            change = None
            try:
                while True:
                    change = camera_changes.get_nowait()
            except queue.Empty:
                pass
            if change is not None:
                revision, settings = change
                service.apply_camera(settings)
                allow_input = False
                status = diagnostics = None
                next_diagnostics = 0.0

            snapshot = service.snapshot
            detected = tuple((device.id, device.name) for device in service.catalog.devices)
            if detected != cameras:
                cameras = detected
                protocol.send("cameras", cameras=[dict(id=i, name=n) for i, n in cameras])

            allowed = snapshot.ready and focused.is_set()
            if allowed != allow_input:
                if not allowed:
                    service.pause()
                elif not snapshot.enabled:
                    service.toggle()
                allow_input = allowed
                snapshot = service.snapshot

            tracked = (allowed and snapshot.enabled and snapshot.tracking != "LOST")
            label = snapshot.error or snapshot.input_error
            if not label:
                label = snapshot.stage
                if snapshot.ready:
                    label = snapshot.recognition_hint if snapshot.enabled else "Управление на паузе"
            pinch = tracked and snapshot.pinch_phase == "PENDING"
            paused = allowed and not snapshot.enabled
            current = (label, tracked, pinch, paused)
            if current != status:
                status = current
                protocol.send("status", text=label, tracking=tracked, pinch=pinch, paused=paused,
                              error=bool(snapshot.error or snapshot.input_error), cameraRevision=revision)

            now = time.monotonic()
            if now >= next_diagnostics:
                next_diagnostics = now + .3
                width, height = snapshot.source_size or (0, 0)
                camera_fps = round(snapshot.camera_fps)
                settings = service.settings
                requested_fps = settings.phone_fps if settings.source == 'scrcpy' else settings.camera_fps
                notice = snapshot.notice
                if camera_fps and requested_fps and abs(camera_fps - requested_fps) > max(3, requested_fps * .2):
                    notice = f'Запрошено {requested_fps} FPS. Камера выдаёт {camera_fps} FPS.'
                details = dict(cameraReady=snapshot.camera_ready, cameraStage=snapshot.camera_stage,
                               cameraError=snapshot.camera_error, cameraName=snapshot.source_name,
                               cameraWidth=width, cameraHeight=height, cameraFps=camera_fps,
                               cameraRevision=revision, cameraNotice=notice,
                               cameraModes=[dict(width=w, height=h) for w, h in service.sources.video_sizes(settings)],
                               modelReady=snapshot.model_ready, modelError=snapshot.model_error,
                               modelFps=round(snapshot.model_fps))
                if details != diagnostics:
                    diagnostics = details
                    protocol.send("diagnostics", **details)
            if preview_requested.is_set():
                preview_requested.clear()
                protocol.send('previewFrame', cameraRevision=revision,
                              jpeg=preview_jpeg(snapshot.frame) if snapshot.camera_ready else '')
    finally:
        stop.set()
        service.close()
        service.wait_closed()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--model", choices=("mediapipe", "hamer"), required=True)
    parser.add_argument("--runtime", type=Path, required=True)
    parser.add_argument("--state", type=Path, required=True)
    parser.add_argument("--camera", default="")
    parser.add_argument('--facing', choices=('front', 'back'), default='front')
    parser.add_argument('--width', type=int, default=0)
    parser.add_argument('--height', type=int, default=0)
    parser.add_argument('--fps', type=int, default=0)
    parser.add_argument("--handedness", choices=("right", "left"), default="right")
    parser.add_argument("--check-image", type=Path)
    args = parser.parse_args()
    args.runtime = args.runtime.resolve()
    args.state = args.state.resolve()
    protocol = Protocol()
    stop = threading.Event()
    try:
        args.state.mkdir(parents=True, exist_ok=True)
        os.environ["TILEVERSE_HAND_TRACKING_STATE"] = str(args.state)
        (check_image if args.check_image else run)(args, protocol, stop)
    except Exception as error:
        protocol.send("status", text=str(error), error=True)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
