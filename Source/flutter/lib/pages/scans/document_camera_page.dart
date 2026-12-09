import 'dart:async';
import 'dart:math' as math;
import 'dart:ui' as ui;
import 'package:camera/camera.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:shared_preferences/shared_preferences.dart';
import '../../utils/paper_cv.dart';
import '../../utils/paper_detector.dart';

/// A page taken by the camera (or imported): the photo and the paper's corners found in it (null: the whole photo).
class CapturedPage {
  final Uint8List bytes;
  final List<double>? corners;
  const CapturedPage(this.bytes, this.corners);
}

/// What the camera hands back: the pages, and whether each should be checked (crop, filter) right away, as after
/// taking a single page.
class CameraResult {
  final List<CapturedPage> pages;
  final bool reviewEach;
  const CameraResult(this.pages, {this.reviewEach = false});
}

/// Finds the paper in a photo (upright as it shows), on a small copy decoded by the platform.
Future<List<double>?> findPaperInPhoto(Uint8List bytes) async {
  try {
    final codec = await ui.instantiateImageCodec(bytes, targetWidth: 360);
    final frame = await codec.getNextFrame();
    final image = frame.image;
    final data = await image.toByteData(format: ui.ImageByteFormat.rawRgba);
    final width = image.width, height = image.height;
    image.dispose();
    if (data == null) return null;
    return await compute(findPaper, grayFromRgba(data.buffer.asUint8List(), width, height));
  } catch (_) {
    return null;
  }
}

enum _Flash { off, auto, on }

/// A page taken in this session; its corners arrive once they are found in the photo.
class _Shot {
  final Uint8List bytes;
  List<double>? corners;
  _Shot(this.bytes, [this.corners]);
}

/// The scanner's camera: it outlines the paper while you aim, takes the page by itself once the paper holds still, and
/// takes one page or many in a row. The flash, the automatic shot and the one/many mode are at the top; importing photos,
/// the shutter and the pages taken so far (tap to finish) at the bottom.
class DocumentCameraPage extends StatefulWidget {
  /// At most this many pages; 1 takes a single page (a retake).
  final int maxPages;
  const DocumentCameraPage({super.key, this.maxPages = 50});

  static Future<CameraResult?> open(BuildContext context, {int maxPages = 50}) => Navigator.push<CameraResult>(context,
      MaterialPageRoute(fullscreenDialog: true, builder: (_) => DocumentCameraPage(maxPages: maxPages)));

  @override
  State<DocumentCameraPage> createState() => _DocumentCameraPageState();
}

class _DocumentCameraPageState extends State<DocumentCameraPage> with WidgetsBindingObserver {
  // Settings kept between scans and app starts, as a scanner app remembers them.
  static bool _autoShot = true;
  static bool _many = true;
  static _Flash _flash = _Flash.off;
  static const _settingsKey = 'scan_camera_settings';

  static Future<void> _loadSettings() async {
    try {
      final saved = (await SharedPreferences.getInstance()).getString(_settingsKey)?.split(',');
      if (saved == null || saved.length != 3) return;
      _autoShot = saved[0] == '1';
      _many = saved[1] == '1';
      _flash = _Flash.values[int.tryParse(saved[2])?.clamp(0, _Flash.values.length - 1) ?? 0];
    } catch (_) {}
  }

  static Future<void> _saveSettings() async {
    try {
      await (await SharedPreferences.getInstance()).setString(_settingsKey, '${_autoShot ? 1 : 0},${_many ? 1 : 0},${_flash.index}');
    } catch (_) {}
  }

  CameraController? _camera;
  String? _error;
  int _sensorTurns = 1;
  /// The paper's corners on screen (0–1 of the preview), or null while none is found.
  List<Offset>? _paper;
  bool _detecting = false;
  DateTime _lastFrame = DateTime(0);
  /// How long the paper has held still, for the automatic shot.
  int _still = 0;
  static const _stillNeeded = 7;
  bool _shooting = false;
  bool _flashOverlay = false;
  /// The last frame was blurred: the page is not taken by itself.
  bool _blurred = false;
  /// The pages taken are being looked at: the camera waits.
  bool _paused = false;
  final List<_Shot> _pages = [];
  final List<Future<void>> _pending = [];
  double _minZoom = 1, _maxZoom = 1, _zoom = 1, _zoomAtStart = 1;
  /// Where the user tapped to focus (0–1 of the preview), shown for a moment.
  Offset? _focus;

  bool get _single => widget.maxPages == 1 || !_many;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    SystemChrome.setPreferredOrientations([DeviceOrientation.portraitUp]);
    _loadSettings().whenComplete(() { if (mounted) { setState(() {}); _start(); } });
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    final camera = _camera;
    if (state == AppLifecycleState.inactive || state == AppLifecycleState.paused) {
      _camera = null;
      camera?.dispose();
      if (mounted) setState(() {});
    } else if (state == AppLifecycleState.resumed && camera == null) {
      _start();
    }
  }

  Future<void> _start() async {
    try {
      final cameras = await availableCameras();
      final back = cameras.firstWhere((c) => c.lensDirection == CameraLensDirection.back, orElse: () => cameras.first);
      final camera = CameraController(back, ResolutionPreset.veryHigh, enableAudio: false, imageFormatGroup: ImageFormatGroup.yuv420);
      await camera.initialize();
      if (!mounted) { camera.dispose(); return; }
      _sensorTurns = (back.sensorOrientation ~/ 90) % 4;
      await camera.lockCaptureOrientation(DeviceOrientation.portraitUp);
      try {
        _minZoom = await camera.getMinZoomLevel();
        _maxZoom = math.min(await camera.getMaxZoomLevel(), 8);
        _zoom = _minZoom;
      } catch (_) {}
      await _applyFlash(camera);
      await camera.startImageStream(_onFrame);
      setState(() { _camera = camera; _error = null; });
    } on CameraException catch (e) {
      if (mounted) setState(() => _error = e.code == 'CameraAccessDenied' || e.code == 'CameraAccessDeniedWithoutPrompt'
          ? 'Ứng dụng chưa được dùng camera. Hãy cho phép trong Cài đặt.' : 'Không mở được camera: ${e.description ?? e.code}');
    } catch (e) {
      if (mounted) setState(() => _error = 'Không mở được camera: $e');
    }
  }

  Future<void> _applyFlash(CameraController camera) async {
    try {
      await camera.setFlashMode(switch (_flash) { _Flash.off => FlashMode.off, _Flash.auto => FlashMode.auto, _Flash.on => FlashMode.always });
    } catch (_) {}
  }

  /// A few frames a second: the brightness plane shrunk to about 240 pixels, searched for the paper away from the screen's thread.
  void _onFrame(CameraImage image) {
    final now = DateTime.now();
    if (_detecting || _shooting || _paused || now.difference(_lastFrame).inMilliseconds < 140 || image.planes.isEmpty) return;
    _lastFrame = now;
    _detecting = true;
    final plane = image.planes.first;
    final step = math.max(1, image.width ~/ 240);
    final w = image.width ~/ step, h = image.height ~/ step;
    final small = Uint8List(w * h);
    final bytes = plane.bytes, stride = plane.bytesPerRow;
    for (var y = 0; y < h; y++) {
      final row = y * step * stride;
      for (var x = 0; x < w; x++) { small[y * w + x] = bytes[row + x * step]; }
    }
    compute(analyzeFrame, GrayFrame(small, w, h)).then(_onFrameInfo).whenComplete(() => _detecting = false);
  }

  /// Turns the corners found in the sensor's picture to the screen, and counts how long they hold still and sharp.
  void _onFrameInfo(FrameInfo info) {
    if (!mounted) return;
    final found = info.corners;
    // Only a paper in view can be blurred: a dark or empty frame has no edges to be sharp.
    final blurred = found != null && info.sharpness < blurredBelow;
    List<Offset>? paper;
    if (found != null) {
      paper = [for (var i = 0; i < 4; i++) _turn(Offset(found[i * 2], found[i * 2 + 1]), _sensorTurns)];
      paper = _order(paper);
    }
    final before = _paper;
    final still = paper != null && before != null && [for (var i = 0; i < 4; i++) (paper[i] - before[i]).distance].every((d) => d < 0.025);
    setState(() {
      _paper = paper;
      _blurred = blurred;
      _still = paper == null || blurred ? 0 : still ? _still + 1 : 0;
    });
    if (_autoShot && _still >= _stillNeeded && !_shooting) _shoot();
  }

  static Offset _turn(Offset p, int turns) { for (var i = 0; i < turns; i++) { p = Offset(1 - p.dy, p.dx); } return p; }

  /// Top left, top right, bottom right, bottom left.
  static List<Offset> _order(List<Offset> p) {
    Offset pick(double Function(Offset) score, bool max) => p.reduce((a, b) => (max ? score(a) >= score(b) : score(a) <= score(b)) ? a : b);
    return [pick((o) => o.dx + o.dy, false), pick((o) => o.dy - o.dx, false), pick((o) => o.dx + o.dy, true), pick((o) => o.dy - o.dx, true)];
  }

  Future<void> _shoot() async {
    final camera = _camera;
    if (camera == null || _shooting || _pages.length >= widget.maxPages) return;
    setState(() { _shooting = true; _still = 0; });
    try {
      HapticFeedback.mediumImpact();
      final file = await camera.takePicture();
      setState(() => _flashOverlay = true);
      Future.delayed(const Duration(milliseconds: 120), () { if (mounted) setState(() => _flashOverlay = false); });
      final bytes = await file.readAsBytes();
      final shot = _Shot(bytes);
      _pages.add(shot);
      // The corners are found again on the photo itself, which is sharper than the preview.
      final finding = findPaperInPhoto(bytes).then((corners) => shot.corners = corners);
      _pending.add(finding);
      if (_single || _pages.length >= widget.maxPages) { await _done(); return; }
    } on CameraException catch (e) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text('Không chụp được: ${e.description ?? e.code}')));
    } finally {
      if (mounted) setState(() => _shooting = false);
    }
  }

  Future<void> _import() async {
    final picked = await FilePicker.pickFiles(type: FileType.custom, allowedExtensions: const ['jpg', 'jpeg', 'png']);
    if (picked.isEmpty || !mounted) return;
    setState(() => _shooting = true);
    for (final f in picked.take(widget.maxPages - _pages.length)) {
      final bytes = await f.readAsBytes();
      _pages.add(_Shot(bytes, await findPaperInPhoto(bytes)));
    }
    if (!mounted) return;
    setState(() => _shooting = false);
    if (_single || _pages.length >= widget.maxPages) _done();
  }

  Future<void> _done() async {
    if (_pages.isEmpty) { Navigator.pop(context); return; }
    setState(() => _shooting = true);
    await Future.wait(_pending);
    if (mounted) Navigator.pop(context, CameraResult([for (final s in _pages) CapturedPage(s.bytes, s.corners)], reviewEach: _single));
  }

  /// The pages taken so far: delete one that came out wrong, then go on taking pages or finish.
  Future<void> _review() async {
    setState(() => _paused = true);
    final finish = await showModalBottomSheet<bool>(context: context, backgroundColor: const Color(0xFF1E1E1E), builder: (context) => StatefulBuilder(
      builder: (context, setSheet) => SafeArea(child: Padding(
        padding: const EdgeInsets.fromLTRB(16, 16, 16, 12),
        child: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
          Text('${_pages.length} trang đã chụp', style: const TextStyle(color: Colors.white, fontSize: 16, fontWeight: FontWeight.w600)),
          const SizedBox(height: 12),
          SizedBox(height: 150, child: _pages.isEmpty
              ? const Center(child: Text('Chưa có trang nào', style: TextStyle(color: Colors.white70)))
              : ListView.separated(
                  scrollDirection: Axis.horizontal,
                  itemCount: _pages.length,
                  separatorBuilder: (_, _) => const SizedBox(width: 12),
                  itemBuilder: (context, i) => Stack(clipBehavior: Clip.none, children: [
                    Column(children: [
                      Container(
                        width: 90, height: 120,
                        decoration: BoxDecoration(borderRadius: BorderRadius.circular(4), border: Border.all(color: Colors.white24)),
                        clipBehavior: Clip.antiAlias,
                        child: Image.memory(_pages[i].bytes, fit: BoxFit.cover, cacheWidth: 240, gaplessPlayback: true),
                      ),
                      const SizedBox(height: 4),
                      Text('${i + 1}', style: const TextStyle(color: Colors.white70)),
                    ]),
                    Positioned(right: -8, top: -8, child: IconButton.filled(
                      tooltip: 'Xóa trang ${i + 1}',
                      style: IconButton.styleFrom(backgroundColor: Colors.redAccent, minimumSize: const Size(28, 28), padding: EdgeInsets.zero),
                      iconSize: 16,
                      onPressed: () { setSheet(() => _pages.removeAt(i)); setState(() {}); },
                      icon: const Icon(Icons.close, color: Colors.white),
                    )),
                  ]),
                )),
          const SizedBox(height: 12),
          Row(children: [
            Expanded(child: OutlinedButton.icon(
              style: OutlinedButton.styleFrom(foregroundColor: Colors.white, side: const BorderSide(color: Colors.white38)),
              onPressed: () => Navigator.pop(context, false), icon: const Icon(Icons.photo_camera_outlined), label: const Text('Chụp tiếp'))),
            const SizedBox(width: 12),
            Expanded(child: FilledButton.icon(onPressed: _pages.isEmpty ? null : () => Navigator.pop(context, true),
              icon: const Icon(Icons.check), label: Text('Xong (${_pages.length})'))),
          ]),
        ]),
      )),
    ));
    if (!mounted) return;
    setState(() { _paused = false; _still = 0; });
    if (finish == true) _done();
  }

  /// Focuses (and meters the light) where the user taps.
  Future<void> _focusAt(Offset point) async {
    final camera = _camera;
    if (camera == null) return;
    setState(() => _focus = point);
    try {
      await camera.setFocusPoint(point);
      await camera.setExposurePoint(point);
    } catch (_) {}
    Future.delayed(const Duration(milliseconds: 900), () { if (mounted && _focus == point) setState(() => _focus = null); });
  }

  Future<void> _setZoom(double zoom) async {
    final camera = _camera;
    if (camera == null) return;
    final value = zoom.clamp(_minZoom, _maxZoom);
    if (value == _zoom) return;
    setState(() => _zoom = value);
    try { await camera.setZoomLevel(value); } catch (_) {}
  }

  void _cycleFlash() {
    setState(() => _flash = _Flash.values[(_flash.index + 1) % _Flash.values.length]);
    _saveSettings();
    final camera = _camera;
    if (camera != null) _applyFlash(camera);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    SystemChrome.setPreferredOrientations([]);
    final camera = _camera;
    _camera = null;
    camera?.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final camera = _camera;
    final hint = _error ?? (camera == null ? 'Đang mở camera…'
        : _shooting ? 'Đang chụp…'
        : _blurred ? 'Ảnh đang nhòe, giữ chắc tay'
        : _paper == null ? 'Đưa cả tờ giấy vào khung'
        : _autoShot ? 'Giữ yên máy…' : 'Đã thấy giấy, bấm chụp');
    return Scaffold(
      backgroundColor: Colors.black,
      body: SafeArea(child: Column(children: [
        // Top: close, flash, automatic shot, one or many pages.
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 4),
          child: Row(children: [
            IconButton(tooltip: 'Đóng', color: Colors.white, onPressed: () => Navigator.pop(context), icon: const Icon(Icons.close)),
            const Spacer(),
            IconButton(
              tooltip: switch (_flash) { _Flash.off => 'Đèn flash: tắt', _Flash.auto => 'Đèn flash: tự động', _Flash.on => 'Đèn flash: bật' },
              color: _flash == _Flash.off ? Colors.white : Colors.amberAccent,
              onPressed: _cycleFlash,
              icon: Icon(switch (_flash) { _Flash.off => Icons.flash_off, _Flash.auto => Icons.flash_auto, _Flash.on => Icons.flash_on }),
            ),
            _TopToggle(label: _autoShot ? 'Tự chụp' : 'Thủ công', active: _autoShot, onTap: () { setState(() { _autoShot = !_autoShot; _still = 0; }); _saveSettings(); }),
            if (widget.maxPages > 1) _TopToggle(label: _many ? 'Nhiều trang' : 'Một trang', active: _many, onTap: () { setState(() => _many = !_many); _saveSettings(); }),
          ]),
        ),
        // The preview with the paper outlined.
        Expanded(child: Center(child: camera == null || !camera.value.isInitialized
            ? Padding(padding: const EdgeInsets.all(24), child: Text(hint, textAlign: TextAlign.center, style: const TextStyle(color: Colors.white70)))
            : AspectRatio(
                aspectRatio: 1 / camera.value.aspectRatio,
                // Tap to focus there, pinch to zoom.
                child: LayoutBuilder(builder: (context, box) => GestureDetector(
                  onTapUp: (d) => _focusAt(Offset((d.localPosition.dx / box.maxWidth).clamp(0.0, 1.0), (d.localPosition.dy / box.maxHeight).clamp(0.0, 1.0))),
                  onScaleStart: (_) => _zoomAtStart = _zoom,
                  onScaleUpdate: (d) { if (d.pointerCount > 1) _setZoom(_zoomAtStart * d.scale); },
                  child: Stack(fit: StackFit.expand, children: [
                    CameraPreview(camera),
                    IgnorePointer(child: CustomPaint(painter: _PaperPainter(_paper, ready: _still / _stillNeeded))),
                    if (_focus != null) Positioned(
                      left: _focus!.dx * box.maxWidth - 32, top: _focus!.dy * box.maxHeight - 32,
                      child: IgnorePointer(child: Container(width: 64, height: 64,
                        decoration: BoxDecoration(shape: BoxShape.circle, border: Border.all(color: Colors.amberAccent, width: 2)))),
                    ),
                    if (_zoom > _minZoom + 0.05) Positioned(
                      bottom: 12, left: 0, right: 0,
                      child: Center(child: Container(
                        padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 4),
                        decoration: BoxDecoration(color: Colors.black54, borderRadius: BorderRadius.circular(12)),
                        child: Text('${_zoom.toStringAsFixed(1)}x', style: const TextStyle(color: Colors.white)),
                      )),
                    ),
                    if (_flashOverlay) const ColoredBox(color: Colors.white70),
                  ]),
                )),
              ))),
        Padding(
          padding: const EdgeInsets.only(top: 8),
          child: Text(hint, style: const TextStyle(color: Colors.white70, fontSize: 13)),
        ),
        // Bottom: import, shutter, pages taken.
        Padding(
          padding: const EdgeInsets.fromLTRB(24, 12, 24, 16),
          child: Row(children: [
            SizedBox(width: 64, child: IconButton(tooltip: 'Nhập ảnh', color: Colors.white, iconSize: 30, onPressed: _shooting ? null : _import, icon: const Icon(Icons.photo_library_outlined))),
            Expanded(child: Center(child: _Shutter(
              progress: _autoShot && _paper != null ? (_still / _stillNeeded).clamp(0.0, 1.0) : 0,
              busy: _shooting,
              onTap: camera == null || _shooting ? null : _shoot,
            ))),
            SizedBox(width: 64, child: _pages.isEmpty ? null : GestureDetector(
              onTap: _shooting ? null : _review,
              child: Stack(clipBehavior: Clip.none, children: [
                Container(
                  width: 52, height: 68,
                  decoration: BoxDecoration(border: Border.all(color: Colors.white, width: 2), borderRadius: BorderRadius.circular(4)),
                  clipBehavior: Clip.antiAlias,
                  child: Image.memory(_pages.last.bytes, fit: BoxFit.cover, cacheWidth: 160, gaplessPlayback: true),
                ),
                Positioned(right: -6, top: -6, child: CircleAvatar(radius: 12, backgroundColor: Colors.lightBlueAccent,
                    child: Text('${_pages.length}', style: const TextStyle(fontSize: 12, color: Colors.black, fontWeight: FontWeight.w700)))),
              ]),
            )),
          ]),
        ),
      ])),
    );
  }
}

class _TopToggle extends StatelessWidget {
  final String label;
  final bool active;
  final VoidCallback onTap;
  const _TopToggle({required this.label, required this.active, required this.onTap});
  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(horizontal: 4),
    child: Material(
      color: active ? Colors.lightBlueAccent.withValues(alpha: 0.25) : Colors.white12,
      shape: const StadiumBorder(),
      child: InkWell(
        customBorder: const StadiumBorder(),
        onTap: onTap,
        child: Padding(padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 6),
            child: Text(label, style: TextStyle(color: active ? Colors.lightBlueAccent : Colors.white, fontSize: 13))),
      ),
    ),
  );
}

/// The shutter: a white ring whose edge fills as the paper holds still before the automatic shot.
class _Shutter extends StatelessWidget {
  final double progress;
  final bool busy;
  final VoidCallback? onTap;
  const _Shutter({required this.progress, required this.busy, this.onTap});
  @override
  Widget build(BuildContext context) => GestureDetector(
    onTap: onTap,
    child: SizedBox(width: 78, height: 78, child: Stack(alignment: Alignment.center, children: [
      Container(decoration: BoxDecoration(shape: BoxShape.circle, border: Border.all(color: Colors.white, width: 4))),
      if (progress > 0) SizedBox(width: 78, height: 78, child: CircularProgressIndicator(value: progress, strokeWidth: 4, color: Colors.lightBlueAccent)),
      Container(width: 60, height: 60, decoration: BoxDecoration(shape: BoxShape.circle, color: busy ? Colors.white38 : Colors.white)),
    ])),
  );
}

/// The paper outlined on the preview; the outline turns green as the automatic shot gets ready.
class _PaperPainter extends CustomPainter {
  final List<Offset>? paper;
  final double ready;
  _PaperPainter(this.paper, {required this.ready});
  @override
  void paint(Canvas canvas, Size size) {
    final p = paper;
    if (p == null) return;
    final color = Color.lerp(Colors.lightBlueAccent, Colors.greenAccent, ready.clamp(0.0, 1.0))!;
    final path = Path()..addPolygon([for (final o in p) Offset(o.dx * size.width, o.dy * size.height)], true);
    canvas.drawPath(path, Paint()..color = color.withValues(alpha: 0.22));
    canvas.drawPath(path, Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = 3
      ..strokeJoin = StrokeJoin.round);
  }
  @override
  bool shouldRepaint(_PaperPainter old) => old.paper != paper || old.ready != ready;
}
