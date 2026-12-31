import 'dart:async';
import 'dart:math' as math;
import 'dart:ui' as ui;
import 'package:camera/camera.dart';
import 'package:image/image.dart' as img;
import 'package:file_picker/file_picker.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'scan_overlays.dart';
import 'scan_camera_controls.dart';
import 'package:flutter/services.dart';
import 'package:shared_preferences/shared_preferences.dart';
import '../../utils/reading_orientation.dart';
import '../../utils/paper_cv.dart';
import '../../utils/paper_detector.dart';
import '../../utils/scan_capture.dart';
import '../../utils/scan_frame.dart';
import '../../services/scans/scan_draft.dart';
import '../../utils/scan_pdf_builder.dart';

/// A page taken by the camera (or imported): the photo and the paper's corners found in it (null: the whole photo).
typedef CapturedPage = DraftPage;

typedef QuickEditor =
    Future<CameraEdit> Function(
      BuildContext context,
      CapturedPage page,
      int number,
    );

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
Future<List<double>?> findPaperInPhoto(
  Uint8List bytes, {
  int turns = 0,
  ValueChanged<Uint8List>? thumbnail,
}) async {
  try {
    final buffer = await ui.ImmutableBuffer.fromUint8List(bytes);
    final codec = await ui.instantiateImageCodecWithSize(
      buffer,
      getTargetSize: (w, h) {
        final width = turns.isOdd ? h : w;
        final scale = math.min(360 / width, 900 / math.max(w, h));
        return ui.TargetImageSize(
          width: math.max(1, (w * scale).round()),
          height: math.max(1, (h * scale).round()),
        );
      },
    );
    final frame = await codec.getNextFrame().whenComplete(codec.dispose);
    final image = frame.image;
    final width = image.width, height = image.height;
    ByteData? data;
    try {
      data = await image.toByteData(format: ui.ImageByteFormat.rawRgba);
    } finally {
      image.dispose();
    }
    if (data == null) return null;
    final request = (Uint8List.sublistView(data), width, height, turns);
    if (thumbnail == null) return await compute(findPhotoPaper, request);
    final focal = img.decodeJpgExif(bytes)?.exifIfd[0xa405]?.toInt();
    final (corners, small) = await compute(_findAndPreview, (request, focal));
    if (small != null) thumbnail(small);
    return corners;
  } catch (_) {
    return null;
  }
}

// Use the same page geometry for the capture animation and batch strip
// as for the editor. Never replace the full-resolution source with this JPEG.
(List<double>?, Uint8List?) _findAndPreview(
  ((Uint8List, int, int, int), int?) input,
) {
  final (pixels, w, h, turns) = input.$1;
  final corners = findPhotoPaper(input.$1);
  try {
    var page = img.Image.fromBytes(
      width: w,
      height: h,
      bytes: pixels.buffer,
      bytesOffset: pixels.offsetInBytes,
      numChannels: 4,
      order: img.ChannelOrder.rgba,
    );
    if (corners != null) {
      page = warpToCorners(
        page,
        corners,
        maxSide: 480,
        targetRatio: frontViewRatio(corners, w, h, focal35: input.$2),
      );
    }
    if (turns % 4 != 0) page = img.copyRotate(page, angle: 90 * (turns % 4));
    return (corners, img.encodeJpg(page, quality: 88));
  } catch (_) {
    // A thumbnail failure must not discard a detected crop.
    return (corners, null);
  }
}

/// Estimate the reading direction only when a new photo enters the editor.
/// The stored turns are subsequently shared by crop, undo, preview and PDF.
Future<({List<double>? corners, int turns})> inspectNewPhoto(
  Uint8List bytes, {
  ValueChanged<Uint8List>? thumbnail,
}) async {
  var turns = 0;
  try {
    // Use the platform decoder's upright pixels, as for corner detection.
    // Bound the longer side, including wide landscape and panoramic imports.
    final buffer = await ui.ImmutableBuffer.fromUint8List(bytes);
    final codec = await ui.instantiateImageCodecWithSize(
      buffer,
      getTargetSize: (w, h) {
        if (math.max(w, h) <= 1280) return const ui.TargetImageSize();
        return w >= h
            ? const ui.TargetImageSize(width: 1280)
            : const ui.TargetImageSize(height: 1280);
      },
    );
    final image = (await codec.getNextFrame().whenComplete(
      codec.dispose,
    )).image;
    final w = image.width, h = image.height;
    ByteData? data;
    try {
      data = await image.toByteData(format: ui.ImageByteFormat.rawRgba);
    } finally {
      image.dispose();
    }
    if (data != null) {
      turns = await compute(_readOrientation, (
        data.buffer.asUint8List(),
        w,
        h,
      ));
    }
  } catch (_) {
    // If direction cannot be determined, still keep the original and crop.
  }
  final corners = await findPaperInPhoto(
    bytes,
    turns: turns,
    thumbnail: thumbnail,
  );
  return (corners: corners, turns: turns);
}

int _readOrientation((Uint8List, int, int) input) =>
    readingTurns(grayFromRgba(input.$1, input.$2, input.$3));

enum _Flash { off, auto, on }

/// A page taken in this session; its corners arrive once they are found in the photo.
class _Shot {
  final ScanPhoto photo;
  Uint8List? small;
  List<double>? corners;
  final List<double>? ink;
  int turns = 0;
  CameraEdit? edit;
  CapturedPage get page =>
      edit?.page ?? CapturedPage.fromPhoto(photo, corners, turns: turns);
  Uint8List? get thumbnail => edit?.thumbnail ?? small;
  _Shot(Uint8List bytes, [this.corners, this.ink]) : photo = ScanPhoto(bytes);
  Widget tile(int width) {
    final data = thumbnail;
    return data == null
        ? const Center(
            child: Icon(Icons.description_outlined, color: Colors.white70),
          )
        : Image.memory(
            data,
            fit: BoxFit.contain,
            cacheWidth: width,
            gaplessPlayback: true,
          );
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
  const DocumentCameraPage({
    super.key,
    this.maxPages = ScanDocument.maxPages,
    this.editor,
    this.onBatch,
  });

  static Future<CameraResult?> open(
    BuildContext context, {
    int maxPages = ScanDocument.maxPages,
    QuickEditor? editor,
    ValueChanged<List<CapturedPage>>? onBatch,
  }) => Navigator.push<CameraResult>(
    context,
    MaterialPageRoute(
      fullscreenDialog: true,
      builder: (_) => DocumentCameraPage(
        maxPages: maxPages,
        editor: editor,
        onBatch: onBatch,
      ),
    ),
  );

  @override
  State<DocumentCameraPage> createState() => _DocumentCameraPageState();
}

class _DocumentCameraPageState extends State<DocumentCameraPage>
    with WidgetsBindingObserver {
  // Settings kept between scans and app starts, as a scanner app remembers them.
  static bool _autoShot = true;
  static bool _many = true;
  static _Flash _flash = _Flash.off;
  static const _settingsKey = 'scan_camera_settings';

  static Future<void> _loadSettings() async {
    try {
      final saved = (await SharedPreferences.getInstance())
          .getString(_settingsKey)
          ?.split(',');
      if (saved == null || saved.length != 3) return;
      _autoShot = saved[0] == '1';
      _many = saved[1] == '1';
      _flash =
          _Flash.values[int.tryParse(
                saved[2],
              )?.clamp(0, _Flash.values.length - 1) ??
              0];
    } catch (_) {}
  }

  static Future<void> _saveSettings() async {
    try {
      await (await SharedPreferences.getInstance()).setString(
        _settingsKey,
        '${_autoShot ? 1 : 0},${_many ? 1 : 0},${_flash.index}',
      );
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
      if (!mounted ||
          _leaving ||
          _paused ||
          _pages.isEmpty ||
          _pages.last != shot ||
          shot.small == null) {
        return;
      }
      final box = _overlayKey.currentContext?.findRenderObject() as RenderBox?;
      final tile =
          _thumbnailKey.currentContext?.findRenderObject() as RenderBox?;
      if (box == null || tile == null || !tile.hasSize) return;
      final target = tile.localToGlobal(Offset.zero, ancestor: box) & tile.size;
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
    _loadSettings().whenComplete(() {
      if (mounted) {
        setState(() {});
        _start();
      }
    });
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    final camera = _camera;
    if (state == AppLifecycleState.inactive ||
        state == AppLifecycleState.paused) {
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
      final back = cameras.firstWhere(
        (c) => c.lensDirection == CameraLensDirection.back,
        orElse: () => cameras.first,
      );
      final camera = CameraController(
        back,
        ResolutionPreset.veryHigh,
        enableAudio: false,
        imageFormatGroup: ImageFormatGroup.yuv420,
      );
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
      setState(() {
        _camera = camera;
        _error = null;
      });
    } on CameraException catch (e) {
      if (mounted) {
        setState(
          () => _error =
              e.code == 'CameraAccessDenied' ||
                  e.code == 'CameraAccessDeniedWithoutPrompt'
              ? 'Ứng dụng chưa được dùng camera. Hãy cho phép trong Cài đặt.'
              : 'Không mở được camera: ${e.description ?? e.code}',
        );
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
      await camera.setFlashMode(switch (_flash) {
        _Flash.off => FlashMode.off,
        _Flash.auto => FlashMode.auto,
        _Flash.on => FlashMode.always,
      });
    } catch (_) {}
  }

  /// A few frames a second: the brightness plane shrunk to about 240 pixels, searched for the paper away from the screen's thread.
  Future<void> _onFrame(CameraImage image) async {
    final now = DateTime.now();
    if (_detecting ||
        _shooting ||
        _paused ||
        _leaving ||
        now.difference(_lastFrame).inMilliseconds < 140 ||
        image.planes.isEmpty) {
      return;
    }
    if (now.difference(_lastFrame).inMilliseconds > 700) _gate.resetStability();
    _lastFrame = now;
    final plane = image.planes.first;
    final bgra = image.format.group == ImageFormatGroup.bgra8888;
    if (!bgra &&
        image.format.group != ImageFormatGroup.yuv420 &&
        image.planes.length == 1) {
      return;
    }
    final frame = sampleCameraFrame(
      plane.bytes,
      image.width,
      image.height,
      plane.bytesPerRow,
      bgra: bgra,
    );
    if (frame == null) {
      _gate.resetStability();
      return;
    }
    _detecting = true;
    final generation = _generation;
    final turns = previewTurns(image.width, image.height, _sensorTurns);
    try {
      final info = await compute(analyzeFrame, frame);
      if (!mounted ||
          generation != _generation ||
          _paused ||
          _shooting ||
          _leaving ||
          _camera == null) {
        return;
      }
      // Never start a shutter from a stale frame after a slow decode.
      if (DateTime.now().difference(now).inMilliseconds > 650) {
        _gate.resetStability();
        return;
      }
      final corners = info.corners;
      final blurry =
          info.hint == CaptureHint.steady &&
          corners != null &&
          !bgra &&
          defocusedText(
            plane.bytes,
            image.width,
            image.height,
            plane.bytesPerRow,
            corners,
          );
      _onFrameInfo(
        blurry ? FrameInfo(corners, CaptureHint.blurred) : info,
        turns,
      );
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
      final current = [
        for (var i = 0; i < 4; i++)
          _turn(Offset(found[i * 2], found[i * 2 + 1]), turns),
      ];
      final previous = _paper;
      // Smooth only the overlay. The shutter gate always sees raw motion.
      paper = previous == null
          ? current
          : [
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

  static Offset _turn(Offset p, int turns) {
    for (var i = 0; i < turns; i++) {
      p = Offset(1 - p.dy, p.dx);
    }
    return p;
  }

  void _snapshot() {
    if (mounted && !_leaving) {
      widget.onBatch?.call([for (final s in _pages) s.page]);
    }
  }

  bool _leaving = false;

  Future<void> _shoot() async {
    final camera = _camera;
    if (camera == null ||
        _paused ||
        _shooting ||
        _pages.length >= widget.maxPages) {
      return;
    }
    final ink = _ink;
    setState(() {
      _shooting = true;
      _resetCapture();
    });
    try {
      HapticFeedback.mediumImpact();
      final file = await camera.takePicture();
      if (!mounted) return;
      setState(() => _flashOverlay = true);
      Future.delayed(const Duration(milliseconds: 120), () {
        if (mounted) setState(() => _flashOverlay = false);
      });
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
      final finding =
          inspectNewPhoto(
            bytes,
            thumbnail: (small) {
              if (mounted && !_leaving && _pages.contains(shot)) {
                setState(() => shot.small = small);
                _animateShot(shot);
              }
            },
          ).then((result) {
            if (!mounted || !_pages.contains(shot)) return;
            setState(() {
              shot.corners = result.corners;
              shot.turns = result.turns;
            });
            _snapshot();
          });
      _pending.add(finding);
      finding.whenComplete(() => _pending.remove(finding));
      if (_single || _pages.length >= widget.maxPages) {
        await _done();
        return;
      }
    } on CameraException catch (e) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text('Không chụp được: ${e.description ?? e.code}'),
          ),
        );
      }
    } catch (_) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            content: Text('Không đọc được ảnh vừa chụp. Hãy chụp lại.'),
          ),
        );
      }
    } finally {
      if (mounted && !_leaving) setState(() => _shooting = false);
    }
  }

  Future<void> _quickEdit() async {
    final editor = widget.editor;
    if (editor == null || _pages.isEmpty || _shooting || _paused) return;
    setState(() {
      _paused = true;
      _resetCapture();
    });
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
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            content: Text('Không mở được trang. Ảnh gốc vẫn được giữ.'),
          ),
        );
      }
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
    if (_retaking) {
      _cancelRetake();
      return;
    }
    if (_pages.isEmpty) {
      _leaving = true;
      Navigator.pop(context);
      return;
    }
    setState(() {
      _paused = true;
      _resetCapture();
    });
    final choice = await showDialog<bool>(
      context: context,
      builder: (dialog) => AlertDialog(
        title: Text('Đã chụp ${_pages.length} trang'),
        content: const Text(
          'Bạn có thể chuyển sang xem lại để giữ các trang vừa chụp.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(dialog, false),
            child: const Text('Bỏ ảnh'),
          ),
          TextButton(
            onPressed: () => Navigator.pop(dialog),
            child: const Text('Chụp tiếp'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(dialog, true),
            child: const Text('Xem lại'),
          ),
        ],
      ),
    );
    if (!mounted) return;
    setState(() => _paused = false);
    if (choice == true) await _done();
    if (choice == false && mounted) {
      _leaving = true;
      widget.onBatch?.call([]);
      Navigator.pop(context);
    }
  }

  Future<void> _import({required bool fromGallery}) async {
    setState(() {
      _shooting = true;
      _resetCapture();
    });
    try {
      final picked = await FilePicker.pickFiles(
        type: fromGallery ? FileType.image : FileType.custom,
        allowedExtensions: fromGallery ? null : const ['jpg', 'jpeg', 'png'],
        compressionQuality:
            fromGallery && defaultTargetPlatform == TargetPlatform.iOS
            ? 100
            : 0,
      );
      if (picked.isEmpty || !mounted) return;
      final remaining = widget.maxPages - _pages.length;
      if (picked.length > remaining) {
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(
            content: Text(
              'Bạn có thể thêm $remaining trang. Chưa nhập ảnh nào.',
            ),
          ),
        );
        return;
      }
      for (final f in picked) {
        final bytes = await f.readAsBytes();
        final shot = _Shot(bytes);
        final result = await inspectNewPhoto(
          bytes,
          thumbnail: (small) => shot.small = small,
        );
        shot.corners = result.corners;
        shot.turns = result.turns;
        if (!mounted) return;
        _pages.add(shot);
        _snapshot();
      }
      if (_single || _pages.length >= widget.maxPages) await _done();
    } catch (_) {
      if (mounted) {
        ScaffoldMessenger.of(context).showSnackBar(
          const SnackBar(
            content: Text('Không thể mở ảnh. Hãy chọn ảnh JPG hoặc PNG.'),
          ),
        );
      }
    } finally {
      if (mounted && !_leaving) setState(() => _shooting = false);
    }
  }

  Future<void> _done() async {
    if (_pages.isEmpty) {
      Navigator.pop(context);
      return;
    }
    if (_leaving) return;
    _leaving = true;
    setState(() => _shooting = true);
    await Future.wait(_pending);
    if (mounted) {
      Navigator.pop(
        context,
        CameraResult([for (final s in _pages) s.page], reviewEach: _single),
      );
    }
  }

  /// The pages taken so far: delete one that came out wrong, then go on taking pages or finish.
  Future<void> _review() async {
    if (_paused || _leaving || _shooting) return;
    setState(() {
      _paused = true;
      _resetCapture();
    });
    await Future.wait(_pending);
    if (!mounted || _leaving) return;
    final finish = await showModalBottomSheet<bool>(
      context: context,
      backgroundColor: const Color(0xFF1E1E1E),
      builder: (context) => StatefulBuilder(
        builder: (context, setSheet) => SafeArea(
          child: Padding(
            padding: const EdgeInsets.fromLTRB(16, 16, 16, 12),
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.stretch,
              children: [
                Text(
                  '${_pages.length} trang đã chụp',
                  style: const TextStyle(
                    color: Colors.white,
                    fontSize: 16,
                    fontWeight: FontWeight.w600,
                  ),
                ),
                const SizedBox(height: 12),
                SizedBox(
                  height: 150,
                  child: _pages.isEmpty
                      ? const Center(
                          child: Text(
                            'Chưa có trang nào',
                            style: TextStyle(color: Colors.white70),
                          ),
                        )
                      : ListView.separated(
                          scrollDirection: Axis.horizontal,
                          itemCount: _pages.length,
                          separatorBuilder: (_, _) => const SizedBox(width: 12),
                          itemBuilder: (context, i) => Stack(
                            clipBehavior: Clip.none,
                            children: [
                              Column(
                                children: [
                                  Container(
                                    width: 90,
                                    height: 120,
                                    decoration: BoxDecoration(
                                      borderRadius: BorderRadius.circular(4),
                                      border: Border.all(color: Colors.white24),
                                    ),
                                    clipBehavior: Clip.antiAlias,
                                    child: _pages[i].tile(240),
                                  ),
                                  const SizedBox(height: 4),
                                  Text(
                                    '${i + 1}',
                                    style: const TextStyle(
                                      color: Colors.white70,
                                    ),
                                  ),
                                ],
                              ),
                              Positioned(
                                right: -8,
                                top: -8,
                                child: IconButton.filled(
                                  tooltip: 'Xóa trang ${i + 1}',
                                  style: IconButton.styleFrom(
                                    backgroundColor: Colors.redAccent,
                                    minimumSize: const Size(28, 28),
                                    padding: EdgeInsets.zero,
                                  ),
                                  iconSize: 16,
                                  onPressed: () {
                                    setSheet(() => _pages.removeAt(i));
                                    _snapshot();
                                    setState(() {});
                                  },
                                  icon: const Icon(
                                    Icons.close,
                                    color: Colors.white,
                                  ),
                                ),
                              ),
                            ],
                          ),
                        ),
                ),
                const SizedBox(height: 12),
                Row(
                  children: [
                    Expanded(
                      child: OutlinedButton.icon(
                        style: OutlinedButton.styleFrom(
                          foregroundColor: Colors.white,
                          side: const BorderSide(color: Colors.white38),
                        ),
                        onPressed: () => Navigator.pop(context, false),
                        icon: const Icon(Icons.photo_camera_outlined),
                        label: const Text('Chụp tiếp'),
                      ),
                    ),
                    const SizedBox(width: 12),
                    Expanded(
                      child: FilledButton.icon(
                        onPressed: _pages.isEmpty
                            ? null
                            : () => Navigator.pop(context, true),
                        icon: const Icon(Icons.check),
                        label: Text('Xong (${_pages.length})'),
                      ),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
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
    setState(() {
      _focus = point;
      _resetCapture();
    });
    try {
      await camera.setFocusPoint(point);
      await camera.setExposurePoint(point);
    } catch (_) {}
    Future.delayed(const Duration(milliseconds: 900), () {
      if (mounted && _focus == point) setState(() => _focus = null);
    });
  }

  Future<void> _setZoom(double zoom) async {
    final camera = _camera;
    if (camera == null) return;
    final value = zoom.clamp(_minZoom, _maxZoom);
    if (value == _zoom) return;
    setState(() {
      _zoom = value;
      _resetCapture();
    });
    try {
      await camera.setZoomLevel(value);
    } catch (_) {}
  }

  void _cycleFlash() {
    setState(
      () => _flash = _Flash.values[(_flash.index + 1) % _Flash.values.length],
    );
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
    final hint =
        _error ??
        (camera == null
            ? 'Đang mở camera…'
            : _shooting
            ? 'Đang chụp…'
            : _paused
            ? 'Đang mở trang…'
            : switch (_hint) {
                CaptureHint.missing => 'Đưa cả tờ giấy vào khung',
                CaptureHint.clipped => 'Lùi máy để thấy đủ bốn góc giấy',
                CaptureHint.distant => 'Đưa máy lại gần tài liệu',
                CaptureHint.glare =>
                  'Giấy bị lóa, nghiêng nhẹ máy hoặc tắt đèn flash',
                CaptureHint.dark => 'Thiếu sáng, hãy bật đèn hoặc đổi vị trí',
                CaptureHint.blurred => 'Chữ chưa rõ, chạm vào giấy để lấy nét',
                CaptureHint.duplicate =>
                  'Đã chụp trang ${_pages.length} · Lật trang hoặc bấm chụp',
                CaptureHint.steady =>
                  _autoShot ? 'Giữ yên máy…' : 'Đã thấy giấy, bấm chụp',
                CaptureHint.ready => 'Đang chụp…',
              });
    final busy = _shooting || _paused || _leaving;
    final progress = _autoShot && _paper != null ? _gate.progress : 0.0;
    return PopScope<CameraResult>(
      canPop: _pages.isEmpty && !_shooting && !_paused,
      onPopInvokedWithResult: (popped, _) {
        if (!popped) _close();
      },
      child: Scaffold(
        backgroundColor: Colors.black,
        body: SafeArea(
          child: Stack(
            key: _overlayKey,
            fit: StackFit.expand,
            children: [
              ScanCameraControls(
                preview: camera == null || !camera.value.isInitialized
                    ? Padding(
                        padding: const EdgeInsets.all(24),
                        child: Text(
                          hint,
                          maxLines: 4,
                          overflow: TextOverflow.ellipsis,
                          textAlign: TextAlign.center,
                          style: const TextStyle(color: Colors.white70),
                        ),
                      )
                    : AspectRatio(
                        aspectRatio: 1 / camera.value.aspectRatio,
                        // Tap to focus there, pinch to zoom.
                        child: LayoutBuilder(
                          builder: (context, box) => GestureDetector(
                            onTapUp: (d) => _focusAt(
                              Offset(
                                (d.localPosition.dx / box.maxWidth).clamp(
                                  0.0,
                                  1.0,
                                ),
                                (d.localPosition.dy / box.maxHeight).clamp(
                                  0.0,
                                  1.0,
                                ),
                              ),
                            ),
                            onScaleStart: (_) => _zoomAtStart = _zoom,
                            onScaleUpdate: (d) {
                              if (d.pointerCount > 1) {
                                _setZoom(_zoomAtStart * d.scale);
                              }
                            },
                            child: Stack(
                              fit: StackFit.expand,
                              children: [
                                CameraPreview(camera),
                                IgnorePointer(
                                  child: CustomPaint(
                                    painter: ScanPaperPainter(_paper, progress),
                                  ),
                                ),
                                if (_focus != null)
                                  Positioned(
                                    left: _focus!.dx * box.maxWidth - 32,
                                    top: _focus!.dy * box.maxHeight - 32,
                                    child: IgnorePointer(
                                      child: Container(
                                        width: 64,
                                        height: 64,
                                        decoration: BoxDecoration(
                                          shape: BoxShape.circle,
                                          border: Border.all(
                                            color: Colors.amberAccent,
                                            width: 2,
                                          ),
                                        ),
                                      ),
                                    ),
                                  ),
                                if (_zoom > _minZoom + 0.05)
                                  Positioned(
                                    top: 12,
                                    left: 0,
                                    right: 0,
                                    child: Center(
                                      child: Container(
                                        padding: const EdgeInsets.symmetric(
                                          horizontal: 10,
                                          vertical: 4,
                                        ),
                                        decoration: BoxDecoration(
                                          color: Colors.black54,
                                          borderRadius: BorderRadius.circular(
                                            12,
                                          ),
                                        ),
                                        child: Text(
                                          '${_zoom.toStringAsFixed(1)}x',
                                          style: const TextStyle(
                                            color: Colors.white,
                                          ),
                                        ),
                                      ),
                                    ),
                                  ),
                                if (_flashOverlay)
                                  const ColoredBox(color: Colors.white70),
                              ],
                            ),
                          ),
                        ),
                      ),
                hint: camera == null || !camera.value.isInitialized
                    ? null
                    : hint,
                flash: IconButton(
                  tooltip: switch (_flash) {
                    _Flash.off => 'Đèn flash: tắt',
                    _Flash.auto => 'Đèn flash: tự động',
                    _Flash.on => 'Đèn flash: bật',
                  },
                  color: _flash == _Flash.off ? Colors.white : scanAccent,
                  onPressed: busy ? null : _cycleFlash,
                  icon: Icon(switch (_flash) {
                    _Flash.off => Icons.flash_off,
                    _Flash.auto => Icons.flash_auto,
                    _Flash.on => Icons.flash_on,
                  }),
                ),
                thumbnail: _pages.isEmpty
                    ? null
                    : Container(
                        key: _thumbnailKey,
                        decoration: BoxDecoration(
                          border: Border.all(color: Colors.white, width: 2),
                          borderRadius: BorderRadius.circular(5),
                        ),
                        clipBehavior: Clip.antiAlias,
                        child: _pages.last.tile(160),
                      ),
                auto: _autoShot,
                many: _many,
                busy: busy,
                retaking: _retaking,
                count: _pages.length,
                progress: progress,
                onAuto: () {
                  setState(() {
                    _autoShot = !_autoShot;
                    _resetCapture();
                  });
                  _saveSettings();
                },
                onMany: widget.maxPages <= 1 || _retaking
                    ? null
                    : () {
                        setState(() => _many = !_many);
                        _saveSettings();
                      },
                onShoot: camera == null || !camera.value.isInitialized
                    ? null
                    : _shoot,
                onPhotos: () => _import(fromGallery: true),
                onFiles: () => _import(fromGallery: false),
                onReview: _review,
                onClose: _close,
                onDone: _done,
                onEdit: widget.editor == null ? null : _quickEdit,
              ),
              if (_flight case final flight?)
                ScanFlight(
                  key: ObjectKey(flight.image),
                  thumbnail: flight.image,
                  destination: flight.target,
                  onEnd: () {
                    if (mounted && _flight == flight) {
                      setState(() => _flight = null);
                    }
                  },
                ),
            ],
          ),
        ),
      ),
    );
  }
}
