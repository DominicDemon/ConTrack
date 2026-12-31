import 'dart:math' as math;
import 'dart:typed_data';

import 'package:flutter/material.dart';

/// The four handles must describe a non-degenerate convex page in clockwise
/// screen order. Never send a folded or zero-width crop to perspective warp.
bool validCrop(List<Offset> points) {
  if (points.length != 4) return false;
  for (var i = 0; i < 4; i++) {
    final a = points[(i + 1) % 4] - points[i];
    final b = points[(i + 2) % 4] - points[(i + 1) % 4];
    if (!a.isFinite || a.dx * b.dy - a.dy * b.dx <= .0001) return false;
  }
  return true;
}

/// Place the loupe above or below the handle, with an off-centre sample
/// near the sides so the target stays under the crosshair.
class ScanLoupe extends StatelessWidget {
  const ScanLoupe({super.key, required this.target, required this.viewport});
  final Offset target;
  final Size viewport;

  static Rect bounds(Offset point, Size size) {
    final diameter = math.min(116.0, math.min(size.width, size.height) * .46);
    final radius = diameter / 2;
    final x = point.dx.clamp(radius, size.width - radius);
    final distance = radius + 32;
    final y = point.dy >= diameter + 32
        ? point.dy - distance
        : point.dy + distance;
    return Rect.fromCircle(
      center: Offset(x, y.clamp(radius, size.height - radius)),
      radius: radius,
    );
  }

  @override
  Widget build(BuildContext context) {
    final rect = bounds(target, viewport);
    return Positioned.fromRect(
      rect: rect,
      child: IgnorePointer(
        child: Stack(
          fit: StackFit.expand,
          children: [
            RawMagnifier(
              size: rect.size,
              magnificationScale: 2.5,
              focalPointOffset: target - rect.center,
              decoration: const MagnifierDecoration(
                shape: CircleBorder(
                  side: BorderSide(color: Colors.white, width: 2),
                ),
                shadows: [BoxShadow(blurRadius: 8, color: Colors.black45)],
              ),
            ),
            const Center(
              child: Icon(
                Icons.add,
                size: 22,
                color: Colors.lightBlueAccent,
                shadows: [Shadow(color: Colors.black87, blurRadius: 3)],
              ),
            ),
          ],
        ),
      ),
    );
  }
}

/// Overlay only. The animation never owns the full-resolution camera frame.
class ScanFlight extends StatelessWidget {
  final Uint8List thumbnail;
  final Rect destination;
  final VoidCallback onEnd;
  const ScanFlight({
    super.key,
    required this.thumbnail,
    required this.destination,
    required this.onEnd,
  });
  @override
  Widget build(BuildContext context) => IgnorePointer(
    child: LayoutBuilder(
      builder: (context, constraints) {
        final size = constraints.biggest;
        final width = math.min(size.width * .42, size.height * .32);
        final start = Rect.fromCenter(
          center: Offset(size.width * .5, size.height * .42),
          width: width,
          height: width * 1.34,
        );
        return TweenAnimationBuilder<double>(
          tween: Tween(begin: 0, end: 1),
          duration: const Duration(milliseconds: 400),
          curve: Curves.easeInCubic,
          onEnd: onEnd,
          child: DecoratedBox(
            decoration: BoxDecoration(
              color: Colors.white,
              borderRadius: BorderRadius.circular(5),
              boxShadow: const [
                BoxShadow(blurRadius: 12, color: Colors.black45),
              ],
            ),
            child: Padding(
              padding: const EdgeInsets.all(2),
              child: ClipRRect(
                borderRadius: BorderRadius.circular(3),
                child: Image.memory(
                  thumbnail,
                  cacheWidth: 320,
                  fit: BoxFit.cover,
                ),
              ),
            ),
          ),
          builder: (context, t, child) => Stack(
            children: [
              Positioned.fromRect(
                rect: Rect.lerp(start, destination, t)!,
                child: child!,
              ),
            ],
          ),
        );
      },
    ),
  );
}
