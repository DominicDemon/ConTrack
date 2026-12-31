import 'package:flutter/material.dart';

/// A long text of a list card: three lines at most, with a button to read the rest only when there is more.
class CollapsibleText extends StatefulWidget {
  const CollapsibleText(this.text, {super.key});

  static const maxLines = 3;

  final TextSpan text;

  @override
  State<CollapsibleText> createState() => _CollapsibleTextState();
}

class _CollapsibleTextState extends State<CollapsibleText> {
  bool _open = false;

  bool _isLong(BuildContext context, double width) {
    final painter = TextPainter(
      text: TextSpan(
        style: DefaultTextStyle.of(context).style,
        children: [widget.text],
      ),
      maxLines: CollapsibleText.maxLines,
      textDirection: Directionality.of(context),
      textScaler: MediaQuery.textScalerOf(context),
    )..layout(maxWidth: width);
    final long = painter.didExceedMaxLines;
    painter.dispose();
    return long;
  }

  @override
  Widget build(BuildContext context) => LayoutBuilder(
    builder: (context, box) => Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text.rich(
          widget.text,
          maxLines: _open ? null : CollapsibleText.maxLines,
          overflow: _open ? null : TextOverflow.ellipsis,
        ),
        if (_isLong(context, box.maxWidth))
          TextButton(
            onPressed: () => setState(() => _open = !_open),
            style: TextButton.styleFrom(
              visualDensity: VisualDensity.compact,
              padding: EdgeInsets.zero,
              alignment: Alignment.centerLeft,
            ),
            child: Text(
              _open ? 'Thu gọn' : 'Xem thêm',
              style: const TextStyle(fontSize: 12),
            ),
          ),
      ],
    ),
  );
}
