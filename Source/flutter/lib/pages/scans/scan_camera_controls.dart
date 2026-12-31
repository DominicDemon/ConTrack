import 'package:flutter/material.dart';

/// The app's blue, light enough to read over the camera and the black page viewer.
const scanAccent = Color(0xff7cc0f5);
const _paper = Color(0xff3d9be9);

/// The tint belongs to the preview only. Neither the original nor the PDF
/// receives any paint, including when the shutter fires while the page moves.
class ScanPaperPainter extends CustomPainter {
  final List<Offset>? corners;
  final double progress;
  const ScanPaperPainter(this.corners, this.progress);

  @override
  void paint(Canvas canvas, Size size) {
    final points = corners;
    if (points == null || points.length != 4) return;
    final path = Path()
      ..addPolygon([
        for (final point in points) point.scale(size.width, size.height),
      ], true);
    canvas.save();
    canvas.clipRect(Offset.zero & size);
    canvas.drawPath(
      Path()
        ..fillType = PathFillType.evenOdd
        ..addRect(Offset.zero & size)
        ..addPath(path, Offset.zero),
      Paint()..color = const Color(0x28000000),
    );
    canvas.drawPath(
      path,
      Paint()..color = _paper.withValues(alpha: .32 + .12 * progress),
    );
    canvas.drawPath(
      path,
      Paint()
        ..color = _paper
        ..style = PaintingStyle.stroke
        ..strokeWidth = 3.5
        ..strokeJoin = StrokeJoin.round,
    );
    canvas.restore();
  }

  @override
  bool shouldRepaint(ScanPaperPainter old) =>
      old.corners != corners || old.progress != progress;
}

/// Keep the camera viewport stable when more pages arrive in a batch.
class ScanCameraControls extends StatelessWidget {
  final Widget preview, flash;
  final Widget? thumbnail;
  final String? hint;
  final bool auto, many, busy, retaking;
  final int count;
  final double progress;
  final VoidCallback onAuto, onClose, onPhotos, onFiles, onReview, onDone;
  final VoidCallback? onMany, onShoot, onEdit;
  const ScanCameraControls({
    super.key,
    required this.preview,
    required this.flash,
    this.thumbnail,
    this.hint,
    required this.auto,
    required this.many,
    required this.busy,
    required this.retaking,
    required this.count,
    required this.progress,
    required this.onAuto,
    required this.onClose,
    required this.onPhotos,
    required this.onFiles,
    required this.onReview,
    required this.onDone,
    this.onMany,
    this.onShoot,
    this.onEdit,
  });

  @override
  Widget build(BuildContext context) {
    final canImport = !busy && !retaking;
    return Column(
      children: [
        SizedBox(
          height: 50,
          child: Row(
            children: [
              flash,
              Expanded(
                child: _Mode(
                  icon: auto
                      ? Icons.center_focus_strong
                      : Icons.touch_app_outlined,
                  text: auto ? 'Tự chụp' : 'Thủ công',
                  active: auto,
                  action: busy ? null : onAuto,
                ),
              ),
              if (onMany != null)
                Expanded(
                  child: _Mode(
                    icon: many ? Icons.layers_outlined : Icons.crop_portrait,
                    text: many ? 'Nhiều trang' : 'Một trang',
                    active: many,
                    action: busy ? null : onMany,
                  ),
                ),
            ],
          ),
        ),
        Expanded(
          child: Stack(
            fit: StackFit.expand,
            children: [
              Center(child: preview),
              if (hint != null)
                Positioned(
                  bottom: 10,
                  left: 16,
                  right: 16,
                  child: IgnorePointer(
                    child: Center(
                      child: DecoratedBox(
                        decoration: BoxDecoration(
                          color: Colors.black.withValues(alpha: .72),
                          borderRadius: BorderRadius.circular(16),
                        ),
                        child: Padding(
                          padding: const EdgeInsets.symmetric(
                            horizontal: 14,
                            vertical: 7,
                          ),
                          child: Text(
                            hint!,
                            maxLines: 2,
                            overflow: TextOverflow.ellipsis,
                            textAlign: TextAlign.center,
                            style: const TextStyle(
                              color: Colors.white,
                              fontSize: 13,
                              fontWeight: FontWeight.w500,
                            ),
                          ),
                        ),
                      ),
                    ),
                  ),
                ),
              if (thumbnail != null && !retaking)
                Positioned(
                  top: 10,
                  right: 12,
                  child: Material(
                    color: Colors.black87,
                    borderRadius: BorderRadius.circular(5),
                    clipBehavior: Clip.antiAlias,
                    child: Semantics(
                      button: true,
                      label: 'Xem các trang đã chụp',
                      child: InkWell(
                        onTap: busy ? null : onReview,
                        child: SizedBox(
                          width: 48,
                          height: 62,
                          child: thumbnail,
                        ),
                      ),
                    ),
                  ),
                ),
            ],
          ),
        ),
        SizedBox(
          height: 92,
          child: Row(
            children: [
              Expanded(
                child: TextButton(
                  onPressed: busy ? null : onClose,
                  style: TextButton.styleFrom(foregroundColor: Colors.white),
                  child: FittedBox(
                    fit: BoxFit.scaleDown,
                    child: Text(
                      retaking ? 'Giữ ảnh cũ' : 'Hủy',
                      style: const TextStyle(
                        decoration: TextDecoration.underline,
                        decorationColor: Colors.white,
                      ),
                    ),
                  ),
                ),
              ),
              _Shutter(
                progress: progress,
                busy: busy,
                count: count,
                onTap: busy ? null : onShoot,
              ),
              Expanded(
                child: count == 0 || retaking
                    ? const SizedBox.shrink()
                    : Center(
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            TextButton(
                              onPressed: busy ? null : onDone,
                              style: TextButton.styleFrom(
                                foregroundColor: scanAccent,
                                minimumSize: const Size(60, 42),
                                tapTargetSize: MaterialTapTargetSize.shrinkWrap,
                              ),
                              child: const Text(
                                'Xong',
                                style: TextStyle(
                                  fontWeight: FontWeight.w700,
                                  fontSize: 16,
                                ),
                              ),
                            ),
                            if (onEdit != null)
                              TextButton(
                                onPressed: busy ? null : onEdit,
                                style: TextButton.styleFrom(
                                  foregroundColor: Colors.white,
                                  minimumSize: const Size(60, 42),
                                  tapTargetSize:
                                      MaterialTapTargetSize.shrinkWrap,
                                ),
                                child: const FittedBox(
                                  fit: BoxFit.scaleDown,
                                  child: Text(
                                    'Sửa nhanh',
                                    style: TextStyle(fontSize: 12),
                                  ),
                                ),
                              ),
                          ],
                        ),
                      ),
              ),
            ],
          ),
        ),
        SizedBox(
          height: 48,
          child: Row(
            children: [
              Expanded(
                child: Tooltip(
                  message: 'Nhập ảnh',
                  child: TextButton(
                    onPressed: canImport ? onPhotos : null,
                    style: TextButton.styleFrom(
                      foregroundColor: Colors.white70,
                    ),
                    child: const Text('Ảnh'),
                  ),
                ),
              ),
              const VerticalDivider(
                width: 1,
                indent: 14,
                endIndent: 14,
                color: Colors.white38,
              ),
              Expanded(
                child: Semantics(
                  selected: true,
                  child: const Center(
                    child: Text(
                      'Quét',
                      style: TextStyle(
                        color: Colors.white,
                        fontWeight: FontWeight.w700,
                        fontSize: 16,
                      ),
                    ),
                  ),
                ),
              ),
              const VerticalDivider(
                width: 1,
                indent: 14,
                endIndent: 14,
                color: Colors.white38,
              ),
              Expanded(
                child: Tooltip(
                  message: 'Nhập tệp JPG hoặc PNG',
                  child: TextButton(
                    onPressed: canImport ? onFiles : null,
                    style: TextButton.styleFrom(
                      foregroundColor: Colors.white70,
                    ),
                    child: const Text('Tệp'),
                  ),
                ),
              ),
            ],
          ),
        ),
      ],
    );
  }
}

class _Mode extends StatelessWidget {
  final IconData icon;
  final String text;
  final bool active;
  final VoidCallback? action;
  const _Mode({
    required this.icon,
    required this.text,
    required this.active,
    required this.action,
  });
  @override
  Widget build(BuildContext context) => Semantics(
    toggled: active,
    child: TextButton(
      onPressed: action,
      style: TextButton.styleFrom(
        foregroundColor: active ? scanAccent : Colors.white,
        padding: const EdgeInsets.symmetric(horizontal: 6),
      ),
      child: FittedBox(
        fit: BoxFit.scaleDown,
        child: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            Icon(icon, size: 18),
            const SizedBox(width: 6),
            Text(
              text,
              style: const TextStyle(fontWeight: FontWeight.w600, fontSize: 14),
            ),
          ],
        ),
      ),
    ),
  );
}

/// The shutter: a white ring whose edge fills as the paper holds still before the automatic shot.
class _Shutter extends StatelessWidget {
  final double progress;
  final bool busy;
  final VoidCallback? onTap;
  final int count;
  const _Shutter({
    required this.progress,
    required this.busy,
    required this.count,
    this.onTap,
  });
  @override
  Widget build(BuildContext context) => GestureDetector(
    onTap: onTap,
    child: Semantics(
      button: true,
      label: 'Chụp tài liệu',
      value: 'Đã chụp $count trang',
      child: SizedBox(
        width: 78,
        height: 78,
        child: Stack(
          alignment: Alignment.center,
          children: [
            Container(
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                border: Border.all(color: Colors.white, width: 4),
              ),
            ),
            if (progress > 0)
              TweenAnimationBuilder<double>(
                duration: Duration(
                  milliseconds: MediaQuery.disableAnimationsOf(context)
                      ? 0
                      : 120,
                ),
                tween: Tween(begin: 0, end: progress),
                builder: (context, value, _) => SizedBox(
                  width: 78,
                  height: 78,
                  child: CircularProgressIndicator(
                    semanticsLabel: 'Giữ yên để tự chụp',
                    value: value,
                    strokeWidth: 4,
                    color: scanAccent,
                  ),
                ),
              ),
            AnimatedContainer(
              duration: const Duration(milliseconds: 140),
              width: 60,
              height: 60,
              alignment: Alignment.center,
              decoration: BoxDecoration(
                shape: BoxShape.circle,
                color: busy
                    ? Colors.white38
                    : count > 0
                    ? scanAccent
                    : Colors.white,
              ),
              child: busy
                  ? const SizedBox.square(
                      dimension: 22,
                      child: CircularProgressIndicator(
                        color: Colors.white,
                        strokeWidth: 2,
                      ),
                    )
                  : ExcludeSemantics(
                      child: Text(
                        '$count',
                        style: const TextStyle(
                          color: Colors.black,
                          fontWeight: FontWeight.w600,
                          fontSize: 19,
                        ),
                      ),
                    ),
            ),
          ],
        ),
      ),
    ),
  );
}
