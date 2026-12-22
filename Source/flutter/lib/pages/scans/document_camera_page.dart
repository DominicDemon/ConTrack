import 'dart:async';
import 'dart:math' as math;
import 'dart:ui' as ui;
import 'package:camera/camera.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'scan_overlays.dart';
import 'package:flutter/services.dart';
import 'package:shared_preferences/shared_preferences.dart';
import '../../utils/paper_cv.dart';
import '../../utils/paper_detector.dart';
import '../../utils/scan_capture.dart';
import '../../utils/scan_frame.dart';
import '../../services/scans/scan_draft.dart';
import '../../utils/scan_pdf_builder.dart';

/// A page taken by the camera (or imported): the photo and the paper's corners found in it (null: the whole photo).
typedef CapturedPage = DraftPage;

typedef QuickEditor = Future<CameraEdit> Function(BuildContext context, CapturedPage page, int number);

class CameraEdit {
  final CapturedPage? page;
  final bool retake;
  final Uint8List? thumbnail;
  const CameraEdit(this.page, {this.retake = false, this.thumbnail});
}

/// What the camera hands back: the pages, and whether each should be checked (crop, filter) right away, as after
/// taking a single page.
class CameraResult {
  final List<CapturedPage> pages;
  final bool reviewEach;
  const CameraResult(this.pages, {this.reviewEach = false});
}

/// Finds the paper in a photo (upright as it shows), on a small copy decoded by the platform.
Future<List<double>?> findPaperInPhoto(Uint8List bytes, {ValueChanged<Uint8List>? thumbnail}) async {
  try {
    final codec = await ui.instantiateImageCodec(bytes, targetWidth: 360);
    final frame = await codec.getNextFrame().whenComplete(codec.dispose);
    final image = frame.image;
    final width = image.width, height = image.height;
    ByteData? data;
    try {
      data = await image.toByteData(format: ui.ImageByteFormat.rawRgba);
      if (thumbnail != null) {
        final small = await image.toByteData(format: ui.ImageByteFormat.png);
        if (small != null) thumbnail(small.buffer.asUint8List());
      }
    } finally {
      image.dispose();
    }
    if (data == null) return null;
    return await compute(findPaper, grayFromRgba(data.buffer.asUint8List(), width, height));
  } catch (_) {
    return null;
  }
}

enum _Flash { off, auto, on }

/// A page taken in this session; its corners arrive once they are found in the photo.
class _Shot {
  final ScanPhoto photo;
  Uint8List? small;
  List<double>? corners;
  final List<double>? ink;
  CameraEdit? edit;
  CapturedPage get page => edit?.page ?? CapturedPage.fromPhoto(photo, corners);
  Uint8List? get thumbnail => edit?.thumbnail ?? small;
  _Shot(Uint8List bytes, [this.corners, this.ink]) : photo = ScanPhoto(bytes);
  Widget tile(int width) {
    final data = thumbnail;
    return data == null ? const Center(child: Icon(Icons.description_outlined,color: Colors.white70)) :
        Image.memory(data, fit: BoxFit.cover, cacheWidth: width, gaplessPlayback: true);
  }
}

/// The scanner's camera: it outlines the paper while you aim, takes the page by itself once the paper holds still, and
/// takes one page or many in a row. The flash, the automatic shot and the one/many mode are at the top; importing photos,
/// the shutter and the pages taken so far (tap to finish) at the bottom.
class DocumentCameraPage extends StatefulWidget {
  /// At most this many pages; 1 takes a single page (a retake).
  final int maxPages;
  final QuickEditor? editor;
  final ValueChanged<List<CapturedPage>>? onBatch;
  const DocumentCameraPage({super.key, this.maxPages = ScanDocument.maxPages, this.editor, this.onBatch});

  static Future<CameraResult?> open(BuildContext context, {int maxPages = ScanDocument.maxPages, QuickEditor? editor, ValueChanged<List<CapturedPage>>? onBatch}) => Navigator.push<CameraResult>(context,
      MaterialPageRoute(fullscreenDialog: true, builder: (_) => DocumentCameraPage(maxPages: maxPages, editor: editor, onBatch: onBatch)));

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
  bool _backgrounded = false;
  bool _starting = false;
  Future<void> _closing = Future.value();

  String? _error;
  int _sensorTurns = 1;
  /// The paper's corners on screen (0–1 of the preview), or null while none is found.
  List<Offset>? _paper;
  bool _detecting = false;
  DateTime _lastFrame = DateTime(0);
  final _gate = CaptureGate();
  CaptureHint _hint = CaptureHint.missing;
  List<double>? _ink;
  int _generation = 0;

  void _resetCapture() {
    _generation++;
    _gate.resetStability();
    _ink = null;
    _paper = null;
    _hint = CaptureHint.missing;
  }

  bool _shooting = false;
  bool _flashOverlay = false;
  final _overlayKey = GlobalKey();
  final _thumbnailKey = GlobalKey();
  ({Uint8List image, Rect target})? _flight;

  void _animateShot(_Shot shot) {
    if (_single || _leaving || MediaQuery.disableAnimationsOf(context)) return;
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!mounted || _leaving || _paused || _pages.isEmpty || _pages.last != shot || shot.small == null) return;
      final box = _overlayKey.currentContext?.findRenderObject() as RenderBox?;
      final tile = _thumbnailKey.currentContext?.findRenderObject() as RenderBox?;
      if (box == null || tile == null || !tile.hasSize) return;
      final target = tile.localToGlobal(Offset.zero,ancestor: box) & tile.size;
      setState(() => _flight = (image: shot.small!, target: target));
    });
  }
  /// The pages taken are being looked at: the camera waits.
  bool _paused = false;
  final List<_Shot> _pages = [];
  bool _retaking = false;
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
      _backgrounded = true;
      _resetCapture();
      _camera = null;
      if (camera != null) _closing = camera.dispose();
      if (mounted) setState(() {});
    } else if (state == AppLifecycleState.resumed) {
      _backgrounded = false;
      if (camera == null) _start();
    }
  }

  Future<void> _start() async {
    if (_starting || _backgrounded || _camera != null || _leaving) return;
    _starting = true;
    CameraController? opening;
    bool inactive() => !mounted || _backgrounded || _leaving;
    try {
      await _closing;
      if (inactive()) return;
      final cameras = await availableCameras();
      if (inactive()) return;
      final back = cameras.firstWhere((c) => c.lensDirection == CameraLensDirection.back, orElse: () => cameras.first);
      final camera = CameraController(back, ResolutionPreset.veryHigh, enableAudio: false, imageFormatGroup: ImageFormatGroup.yuv420);
      opening = camera;
      await camera.initialize();
      if (inactive()) return;
      _sensorTurns = (back.sensorOrientation ~/ 90) % 4;
      await camera.lockCaptureOrientation(DeviceOrientation.portraitUp);
      try {
        _minZoom = await camera.getMinZoomLevel();
        _maxZoom = math.min(await camera.getMaxZoomLevel(), 8);
        _zoom = _minZoom;
      } catch (_) {}
      await _applyFlash(camera);
      if (inactive()) return;
      await camera.startImageStream(_onFrame);
      if (inactive()) return;
      opening = null;
      setState(() { _camera = camera; _error = null; });
    } on CameraException catch (e) {
      if (mounted) {
        setState(() => _error = e.code == 'CameraAccessDenied' || e.code == 'CameraAccessDeniedWithoutPrompt'
          ? 'Ứng dụng chưa được dùng camera. Hãy cho phép trong Cài đặt.' : 'Không mở được camera: ${e.description ?? e.code}');
      }
    } catch (e) {
      if (mounted) setState(() => _error = 'Không mở được camera: $e');
    } finally {
      final retryOnResume = _backgrounded;
      try {
        await opening?.dispose();
      } finally {
        _starting = false;
        if (retryOnResume && !inactive()) _start();
      }
    }
  }

  Future<void> _applyFlash(CameraController camera) async {
    try {
      await camera.setFlashMode(switch (_flash) { _Flash.off => FlashMode.off, _Flash.auto => FlashMode.auto, _Flash.on => FlashMode.always });
    } catch (_) {}
  }

  /// A few frames a second: the brightness plane shrunk to about 240 pixels, searched for the paper away from the screen's thread.
  Future<void> _onFrame(CameraImage image) async {
    final now = DateTime.now();
    if (_detecting || _shooting || _paused || _leaving || now.difference(_lastFrame).inMilliseconds < 140 || image.planes.isEmpty) return;
    if (now.difference(_lastFrame).inMilliseconds > 700) _gate.resetStability();
    _lastFrame = now;
    final plane = image.planes.first;
    final bgra = image.format.group == ImageFormatGroup.bgra8888;
    if (!bgra && image.format.group != ImageFormatGroup.yuv420 && image.planes.length == 1) return;
    final frame = sampleCameraFrame(plane.bytes, image.width, image.height, plane.bytesPerRow, bgra: bgra);
    if (frame == null) {
      _gate.resetStability();
      return;
    }
    _detecting = true;
    final generation = _generation;
    final turns = previewTurns(image.width, image.height, _sensorTurns);
    try {
      final info = await compute(analyzeFrame, frame);
      if (!mounted || generation != _generation || _paused || _shooting || _leaving || _camera == null) return;
      // Never start a shutter from a stale frame after a slow decode.
      if (DateTime.now().difference(now).inMilliseconds > 650) {
        _gate.resetStability();
        return;
      }
      final corners = info.corners;
      final blurry = info.hint == CaptureHint.steady && corners != null && !bgra &&
          defocusedText(plane.bytes, image.width, image.height, plane.bytesPerRow, corners);
      _onFrameInfo(blurry ? FrameInfo(corners, CaptureHint.blurred) : info, turns);
    } catch (error) {
      if (mounted && generation == _generation) {
        _gate.resetStability();
        debugPrint('Scan frame skipped: ${error.runtimeType}');
      }
    } finally {
      _detecting = false;
    }
  }

  /// Turns the corners found in the sensor's picture to the screen, and counts how long they hold still and sharp.
  void _onFrameInfo(FrameInfo info, int turns) {
    if (!mounted) return;
    final found = info.corners;
    List<Offset>? paper;
    if (found != null) {
      final current = [for (var i = 0; i < 4; i++) _turn(Offset(found[i * 2], found[i * 2 + 1]), turns)];
      final previous = _paper;
      // Smooth only the overlay. The shutter gate always sees raw motion.
      paper = previous == null ? current : [
        for (var i = 0; i < 4; i++)
          (previous[i] - current[i]).distance < .035
              ? Offset.lerp(previous[i], current[i], .42)!
              : current[i],
      ];
    }
    setState(() {
      _paper = paper;
      _ink = info.ink.isEmpty ? null : info.ink;
      _hint = _autoShot ? _gate.observe(info) : info.hint;
    });
    if (_autoShot && _hint == CaptureHint.ready) _shoot();
  }

  static Offset _turn(Offset p, int turns) { for (var i = 0; i < turns; i++) { p = Offset(1 - p.dy, p.dx); } return p; }

  void _snapshot() {
    if (mounted && !_leaving) widget.onBatch?.call([for (final s in _pages) s.page]);
  }
  bool _leaving = false;

  Future<void> _shoot() async {
    final camera = _camera;
    if (camera == null || _paused || _shooting || _pages.length >= widget.maxPages) return;
    final ink = _ink;
    setState(() { _shooting = true; _resetCapture(); });
    try {
      HapticFeedback.mediumImpact();
      final file = await camera.takePicture();
      if (!mounted) return;
      setState(() => _flashOverlay = true);
      Future.delayed(const Duration(milliseconds: 120), () { if (mounted) setState(() => _flashOverlay = false); });
      final bytes = await file.readAsBytes();
      if (!mounted) return;
      final shot = _Shot(bytes, null, ink);
      _gate.remember(ink);
      if (_retaking && _pages.isNotEmpty) {
        _pages.last = shot;
        _retaking = false;
      } else {
        _pages.add(shot);
      }
      // The corners are found again on the photo itself, which is sharper than the preview.
      _snapshot();
      final finding = findPaperInPhoto(bytes, thumbnail: (small) {
        if (mounted && !_leaving && _pages.contains(shot)) {
          setState(() => shot.small = small);
          _animateShot(shot);
        }
      }).then((corners) {
        shot.corners = corners;
        if (corners != null && _pages.contains(shot)) _snapshot();
      });
      _pending.add(finding);
      finding.whenComplete(() => _pending.remove(finding));
      if (_single || _pages.length >= widget.maxPages) { await _done(); return; }
    } on CameraException catch (e) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text('Không chụp được: ${e.description ?? e.code}')));
    } catch (_) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Không đọc được ảnh vừa chụp. Hãy chụp lại.')));
    } finally {
      if (mounted && !_leaving) setState(() => _shooting = false);
    }
  }

  Future<void> _quickEdit() async {
    final editor = widget.editor;
    if (editor == null || _pages.isEmpty || _shooting || _paused) return;
    setState(() { _paused = true; _resetCapture(); });
    try {
      await Future.wait(_pending);
      if (!mounted) return;
      final result = await editor(context, _pages.last.page, _pages.length);
      if (!mounted) return;
      if (result.page == null) {
        _pages.removeLast();
      } else {
        _pages.last.edit = result;
        _retaking = result.retake;
      }
      _snapshot();
    } catch (_) {
      if (mounted) ScaffoldMessenger.of(context).showSnackBar(const SnackBar(content: Text('Không mở được trang. Ảnh gốc vẫn được giữ.')));
    } finally {
      if (mounted) {
        setState(() {
          _paused = false;
          _gate.remember(_retaking || _pages.isEmpty ? null : _pages.last.ink);
        });
      }
    }
  }

  void _cancelRetake() => setState(() {
    _resetCapture();
    _retaking = false;
    _gate.remember(_pages.last.ink);
  });

  Future<void> _close() async {
    if (_shooting || _paused || _leaving) return;
    if (_retaking) { _cancelRetake(); return; }
    if (_pages.isEmpty) { _leaving = true; Navigator.pop(context); return; }
    setState(() { _paused = true; _resetCapture(); });
    final choice = await showDialog<bool>(context: context, builder: (dialog) => AlertDialog(
      title: Text('Đã chụp ${_pages.length} trang'),
      content: const Text('Bạn có thể chuyển sang xem lại để giữ các trang vừa chụp.'),
      actions: [
        TextButton(onPressed: () => Navigator.pop(dialog, false), child: const Text('Bỏ ảnh')),
        TextButton(onPressed: () => Navigator.pop(dialog), child: const Text('Chụp tiếp')),
        FilledButton(onPressed: () => Navigator.pop(dialog, true), child: const Text('Xem lại')),
      ],
    ));
    if (!mounted) return;
    setState(() => _paused = false);
    if (choice == true) await _done();
    if (choice == false && mounted) {
      _leaving = true;
      widget.onBatch?.call([]);
      Navigator.pop(context);
    }
  }

  Future<void> _import() async {
    setState(() { _shooting = true; _resetCapture(); });
    try {
      final picked = await FilePicker.pickFiles(type: FileType.custom, allowedExtensions: const ['jpg', 'jpeg', 'png']);
      if (picked.isEmpty || !mounted) return;
      final remaining = widget.maxPages - _pages.length;
      if (picked.length > remaining) {
        ScaffoldMessenger.of(context).showSnackBar(SnackBar(content: Text('Bạn có thể thêm $remaining trang. Chưa nhập ảnh nào.')));
        return;
      }
      for (final f in picked) {
        final bytes = await f.readAsBytes();
        final shot = _Shot(bytes);
        shot.corners = await findPaperInPhoto(bytes, thumbnail: (small) => shot.small = small);
        if (!mounted) return;
        _pages.add(shot);
        _snapshot();
      }
      if (_single || _pages.length >= widget.maxPages) await _done();
    } finally {
      if (mounted && !_leaving) setState(() => _shooting = false);
    }
  }

  Future<void> _done() async {
    if (_pages.isEmpty) { Navigator.pop(context); return; }
    if (_leaving) return;
    _leaving = true;
    setState(() => _shooting = true);
    await Future.wait(_pending);
    if (mounted) Navigator.pop(context, CameraResult([for (final s in _pages) s.page], reviewEach: _single));
  }

  /// The pages taken so far: delete one that came out wrong, then go on taking pages or finish.
  Future<void> _review() async {
    setState(() { _paused = true; _resetCapture(); });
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
                        child: _pages[i].tile(240),
                      ),
                      const SizedBox(height: 4),
                      Text('${i + 1}', style: const TextStyle(color: Colors.white70)),
                    ]),
                    Positioned(right: -8, top: -8, child: IconButton.filled(
                      tooltip: 'Xóa trang ${i + 1}',
                      style: IconButton.styleFrom(backgroundColor: Colors.redAccent, minimumSize: const Size(28, 28), padding: EdgeInsets.zero),
                      iconSize: 16,
                      onPressed: () { setSheet(() => _pages.removeAt(i)); _snapshot(); setState(() {}); },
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
    setState(() {
      _paused = false;
      _gate.remember(_pages.isEmpty ? null : _pages.last.ink);
    });
    if (finish == true) _done();
  }

  /// Focuses (and meters the light) where the user taps.
  Future<void> _focusAt(Offset point) async {
    final camera = _camera;
    if (camera == null) return;
    setState(() { _focus = point; _resetCapture(); });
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
    setState(() { _zoom = value; _resetCapture(); });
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
        : _paused ? 'Đang mở trang…'
        : switch (_hint) {
            CaptureHint.missing => 'Đưa cả tờ giấy vào khung',
            CaptureHint.clipped => 'Lùi máy để thấy đủ bốn góc giấy',
            CaptureHint.distant => 'Đưa máy lại gần tài liệu',
            CaptureHint.glare => 'Giấy bị lóa, nghiêng nhẹ máy hoặc tắt đèn flash',
            CaptureHint.dark => 'Thiếu sáng, hãy bật đèn hoặc đổi vị trí',
            CaptureHint.blurred => 'Chữ chưa rõ, chạm vào giấy để lấy nét',
            CaptureHint.duplicate => 'Đã chụp trang ${_pages.length} · Lật trang hoặc bấm chụp',
            CaptureHint.steady => _autoShot ? 'Giữ yên máy…' : 'Đã thấy giấy, bấm chụp',
            CaptureHint.ready => 'Đang chụp…',
          });
    final outline = switch (_hint) {
      CaptureHint.glare || CaptureHint.dark || CaptureHint.blurred || CaptureHint.clipped || CaptureHint.distant => Colors.redAccent,
      CaptureHint.duplicate => Colors.lightBlueAccent,
      CaptureHint.ready => Colors.greenAccent,
      _ => _autoShot ? Color.lerp(Colors.amber, Colors.greenAccent, _gate.progress)! : Colors.greenAccent,
    };
    return PopScope<CameraResult>(
      canPop: _pages.isEmpty && !_shooting && !_paused,
      onPopInvokedWithResult: (popped, _) { if (!popped) _close(); },
      child: Scaffold(
      backgroundColor: Colors.black,
      body: SafeArea(child: Stack(key: _overlayKey, fit: StackFit.expand, children: [
        Column(children: [
        // Top: close, flash, automatic shot, one or many pages.
        Padding(
          padding: const EdgeInsets.symmetric(horizontal: 4, vertical: 4),
          child: Row(children: [
            IconButton(tooltip: 'Đóng', color: Colors.white, onPressed: _close, icon: const Icon(Icons.close)),
            IconButton(
              tooltip: switch (_flash) { _Flash.off => 'Đèn flash: tắt', _Flash.auto => 'Đèn flash: tự động', _Flash.on => 'Đèn flash: bật' },
              color: _flash == _Flash.off ? Colors.white : Colors.amberAccent,
              onPressed: _cycleFlash,
              icon: Icon(switch (_flash) { _Flash.off => Icons.flash_off, _Flash.auto => Icons.flash_auto, _Flash.on => Icons.flash_on }),
            ),
            Flexible(child: _TopToggle(label: _autoShot ? 'Tự chụp' : 'Thủ công', active: _autoShot, onTap: () { setState(() { _autoShot = !_autoShot; _resetCapture(); }); _saveSettings(); })),
            if (widget.maxPages > 1 && !_retaking) Flexible(child: _TopToggle(label: _many ? 'Nhiều trang' : 'Một trang', active: _many, onTap: () { setState(() => _many = !_many); _saveSettings(); })),
          ]),
        ),
        // The preview with the paper outlined.
        Expanded(child: Center(child: camera == null || !camera.value.isInitialized
            ? Padding(padding: const EdgeInsets.all(24), child: Text(hint, maxLines: 4, overflow: TextOverflow.ellipsis, textAlign: TextAlign.center, style: const TextStyle(color: Colors.white70)))
            : AspectRatio(
                aspectRatio: 1 / camera.value.aspectRatio,
                // Tap to focus there, pinch to zoom.
                child: LayoutBuilder(builder: (context, box) => GestureDetector(
                  onTapUp: (d) => _focusAt(Offset((d.localPosition.dx / box.maxWidth).clamp(0.0, 1.0), (d.localPosition.dy / box.maxHeight).clamp(0.0, 1.0))),
                  onScaleStart: (_) => _zoomAtStart = _zoom,
                  onScaleUpdate: (d) { if (d.pointerCount > 1) _setZoom(_zoomAtStart * d.scale); },
                  child: Stack(fit: StackFit.expand, children: [
                    CameraPreview(camera),
                    IgnorePointer(child: CustomPaint(painter: _PaperPainter(_paper, outline))),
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
          padding: const EdgeInsets.fromLTRB(12, 8, 12, 0),
          child: AnimatedSwitcher(
            duration: const Duration(milliseconds: 150),
            child: DecoratedBox(
              key: ValueKey(hint),
              decoration: BoxDecoration(color: outline.withValues(alpha: .14), borderRadius: BorderRadius.circular(18)),
              child: Padding(
                padding: const EdgeInsets.symmetric(horizontal: 14, vertical: 7),
                child: Row(mainAxisSize: MainAxisSize.min, children: [
                  Icon(switch (_hint) {
                    CaptureHint.glare => Icons.wb_sunny_outlined,
                    CaptureHint.dark => Icons.flash_on_outlined,
                    CaptureHint.blurred => Icons.center_focus_strong,
                    CaptureHint.duplicate => Icons.check_circle_outline,
                    _ => Icons.document_scanner_outlined,
                  }, size: 17, color: outline),
                  const SizedBox(width: 8),
                  Flexible(child: Text(hint, maxLines: 3, overflow: TextOverflow.ellipsis, style: const TextStyle(color: Colors.white, fontSize: 13))),
                ]),
              ),
            ),
          ),
        ),
        if (_pages.isNotEmpty && widget.editor != null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 16),
            child: Row(children: [
              Expanded(child: Text(_retaking ? 'Chụp lại trang ${_pages.length}' : 'Trang ${_pages.length}',
                style: const TextStyle(color: Colors.white, fontWeight: FontWeight.w600))),
              if (_retaking)
                TextButton(onPressed: _shooting ? null : _cancelRetake, child: const Text('Giữ ảnh cũ'))
              else ...[
                TextButton.icon(
                  onPressed: _shooting || _paused ? null : _quickEdit,
                  style: TextButton.styleFrom(foregroundColor: Colors.lightBlueAccent),
                  icon: const Icon(Icons.tune, size: 18), label: const Text('Sửa nhanh')),
                const SizedBox(width: 8),
                FilledButton(onPressed: _shooting || _paused ? null : _done, child: const Text('Xong')),
              ],
            ]),
          ),
        // Bottom: import, shutter, pages taken.
        Padding(
          padding: const EdgeInsets.fromLTRB(24, 12, 24, 16),
          child: Row(children: [
            SizedBox(width: 64, child: IconButton(tooltip: 'Nhập ảnh', color: Colors.white, iconSize: 30, onPressed: _shooting || _paused || _retaking ? null : _import, icon: const Icon(Icons.photo_library_outlined))),
            Expanded(child: Center(child: _Shutter(
              progress: _autoShot && _paper != null ? _gate.progress : 0,
              busy: _shooting,
              onTap: camera == null || _shooting ? null : _shoot,
            ))),
            SizedBox(width: 64, child: _pages.isEmpty ? null : GestureDetector(
              onTap: _shooting || _paused || _retaking ? null : _review,
              child: Stack(clipBehavior: Clip.none, children: [
                Container(
                  key: _thumbnailKey, width: 52, height: 68,
                  decoration: BoxDecoration(border: Border.all(color: Colors.white, width: 2), borderRadius: BorderRadius.circular(4)),
                  clipBehavior: Clip.antiAlias,
                  child: _pages.last.tile(160),
                ),
                Positioned(right: -6, top: -6, child: CircleAvatar(radius: 12, backgroundColor: Colors.lightBlueAccent,
                    child: Text('${_pages.length}', style: const TextStyle(fontSize: 12, color: Colors.black, fontWeight: FontWeight.w700)))),
              ]),
            )),
          ]),
        ),
        ]),
        if (_flight case final flight?) ScanFlight(
          key: ObjectKey(flight.image), thumbnail: flight.image, destination: flight.target,
          onEnd: () { if (mounted && _flight == flight) setState(() => _flight = null); },
        ),
      ])),
    ));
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
            child: FittedBox(fit: BoxFit.scaleDown, child: Text(label, style: TextStyle(color: active ? Colors.lightBlueAccent : Colors.white, fontSize: 13)))),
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
      if (progress > 0) TweenAnimationBuilder<double>(
        duration: Duration(milliseconds: MediaQuery.disableAnimationsOf(context) ? 0 : 120),
        tween: Tween(begin: 0, end: progress),
        builder: (context, value, _) => SizedBox(width: 78, height: 78, child: CircularProgressIndicator(
          semanticsLabel: 'Giữ yên để tự chụp', value: value, strokeWidth: 4, color: Colors.lightBlueAccent)),
      ),
      Container(width: 60, height: 60, decoration: BoxDecoration(shape: BoxShape.circle, color: busy ? Colors.white38 : Colors.white)),
    ])),
  );
}

/// The paper outlined on the preview; the outline turns green as the automatic shot gets ready.
class _PaperPainter extends CustomPainter {
  final List<Offset>? paper;
  final Color color;
  _PaperPainter(this.paper, this.color);
  @override
  void paint(Canvas canvas, Size size) {
    final p = paper;
    if (p == null) return;
    final corners = [for (final o in p) Offset(o.dx * size.width, o.dy * size.height)];
    final path = Path()..addPolygon(corners, true);
    canvas.drawPath(path, Paint()..color = color.withValues(alpha: 0.10));
    final marker = Paint()..color = color..strokeWidth = 4..strokeCap = StrokeCap.round;
    for (var i = 0; i < 4; i++) {
      for (final neighbour in [corners[(i+1)%4], corners[(i+3)%4]]) {
        final edge = neighbour - corners[i];
        if (edge.distance < 1) continue;
        canvas.drawLine(corners[i], corners[i] + edge * math.min(.2, 22 / edge.distance), marker);
      }
    }
    canvas.drawPath(path, Paint()
      ..color = color
      ..style = PaintingStyle.stroke
      ..strokeWidth = 1.5
      ..strokeJoin = StrokeJoin.round);
  }
  @override
  bool shouldRepaint(_PaperPainter old) => old.paper != paper || old.color != color;
}
