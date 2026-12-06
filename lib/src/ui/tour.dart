// The guided tour: the window darkens, one button at a time is lit up with a card saying what it
// does, and Next moves on. Shown the first time Auto Draft opens and again after an update, and
// from Help → Take the tour.
//
// A widget takes part by being wrapped in [TourAnchor] with an id; a step whose widget isn't on
// the screen (a narrow window, nothing open yet) is passed over.
import 'package:flutter/material.dart';

/// A place on the screen the tour can point at
class TourAnchor extends StatefulWidget {
  const TourAnchor({super.key, required this.id, required this.child});
  final String id;
  final Widget child;

  /// The anchors on the screen now, by id
  static final _live = <String, GlobalKey>{};

  /// Where [id] is, in [within]'s coordinates (the screen's without it), or null when it isn't shown.
  /// [within] matters when the window is drawn scaled (a zoom): the tour is scaled with it.
  static Rect? rectOf(String id, {RenderBox? within}) {
    final box = _live[id]?.currentContext?.findRenderObject();
    if (box is! RenderBox || !box.attached || !box.hasSize || box.size.isEmpty) return null;
    var a = box.localToGlobal(Offset.zero), b = box.localToGlobal(box.size.bottomRight(Offset.zero));
    if (within != null && within.attached) {
      a = within.globalToLocal(a);
      b = within.globalToLocal(b);
    }
    return Rect.fromPoints(a, b);
  }

  @override
  State<TourAnchor> createState() => _TourAnchorState();
}

class _TourAnchorState extends State<TourAnchor> {
  final _key = GlobalKey();

  @override
  void initState() {
    super.initState();
    TourAnchor._live[widget.id] = _key;
  }

  @override
  void didUpdateWidget(TourAnchor old) {
    super.didUpdateWidget(old);
    if (old.id != widget.id) {
      if (TourAnchor._live[old.id] == _key) TourAnchor._live.remove(old.id);
      TourAnchor._live[widget.id] = _key;
    }
  }

  @override
  void dispose() {
    if (TourAnchor._live[widget.id] == _key) TourAnchor._live.remove(widget.id);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => KeyedSubtree(key: _key, child: widget.child);
}

class TourStep {
  const TourStep(this.anchor, this.title, this.text);

  /// The [TourAnchor] id; '' for a card in the middle of the window
  final String anchor;
  final String title;
  final String text;
}

/// Runs the tour over the window. Completes when it is finished or skipped: true when it ran to the
/// end. Steps whose anchor isn't on the screen are left out.
Future<bool> showTour(BuildContext context, List<TourStep> steps) async {
  final shown = [
    for (final s in steps)
      if (s.anchor.isEmpty || TourAnchor.rectOf(s.anchor) != null) s,
  ];
  if (shown.isEmpty) return false;
  final finished = await Navigator.of(context, rootNavigator: true).push<bool>(
    PageRouteBuilder<bool>(
      opaque: false,
      barrierDismissible: false,
      transitionDuration: const Duration(milliseconds: 200),
      reverseTransitionDuration: const Duration(milliseconds: 150),
      pageBuilder: (_, _, _) => _Tour(steps: shown),
      transitionsBuilder: (_, a, _, child) => FadeTransition(opacity: a, child: child),
    ),
  );
  return finished ?? false;
}

class _Tour extends StatefulWidget {
  const _Tour({required this.steps});
  final List<TourStep> steps;

  @override
  State<_Tour> createState() => _TourState();
}

class _TourState extends State<_Tour> {
  var _i = 0;
  final _area = GlobalKey();

  /// The step's button in the tour's own coordinates; on the very first frame (before the tour has
  /// a size) it is worked out again straight after
  Rect? _target(String id) {
    final me = _area.currentContext?.findRenderObject();
    if (me is! RenderBox || !me.hasSize) {
      WidgetsBinding.instance.addPostFrameCallback((_) {
        if (mounted) setState(() {});
      });
      return null;
    }
    return TourAnchor.rectOf(id, within: me);
  }

  void _go(int i) {
    if (i >= widget.steps.length) {
      Navigator.of(context).pop(true);
      return;
    }
    setState(() => _i = i.clamp(0, widget.steps.length - 1));
  }

  @override
  Widget build(BuildContext context) {
    final step = widget.steps[_i];
    final t = Theme.of(context);
    final last = _i == widget.steps.length - 1;
    return LayoutBuilder(
      builder: (context, box) {
        final screen = Offset.zero & box.biggest;
        final target = step.anchor.isEmpty ? null : _target(step.anchor)?.inflate(6);
        const cardW = 360.0;
        // the card below the button when there is room, else above it; in the middle without one
        double left, top;
        if (target == null) {
          left = (screen.width - cardW) / 2;
          top = screen.height / 2 - 110;
        } else {
          left = (target.center.dx - cardW / 2).clamp(12.0, screen.width - cardW - 12);
          final below = screen.height - target.bottom;
          top = below > 230 ? target.bottom + 14 : (target.top - 14 - 200).clamp(12.0, screen.height - 212);
        }
        return Material(
          type: MaterialType.transparency,
          child: Stack(
            key: _area,
            children: [
              Positioned.fill(
                child: GestureDetector(
                  behavior: HitTestBehavior.opaque,
                  onTap: () {}, // the window behind waits for the tour
                  child: Stack(
                    fit: StackFit.expand,
                    children: [
                      ClipPath(
                        clipper: _Outside(target),
                        child: const ColoredBox(color: Color(0xA60B1A33)),
                      ),
                      CustomPaint(painter: _Spotlight(target)),
                    ],
                  ),
                ),
              ),
              AnimatedPositioned(
                duration: const Duration(milliseconds: 220),
                curve: Curves.easeOutCubic,
                left: left,
                top: top,
                width: cardW,
                child: Card(
                  key: const ValueKey('tour-card'),
                  elevation: 12,
                  shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
                  child: Padding(
                    padding: const EdgeInsets.fromLTRB(18, 16, 12, 10),
                    child: Column(
                      mainAxisSize: MainAxisSize.min,
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          '${_i + 1} of ${widget.steps.length}',
                          style: t.textTheme.labelSmall?.copyWith(color: t.colorScheme.onSurfaceVariant),
                        ),
                        const SizedBox(height: 4),
                        Text(step.title, style: t.textTheme.titleMedium?.copyWith(fontWeight: FontWeight.w700)),
                        const SizedBox(height: 6),
                        Text(step.text),
                        const SizedBox(height: 10),
                        // the progress: a dot per step
                        Wrap(
                          spacing: 4,
                          runSpacing: 4,
                          children: [
                            for (var k = 0; k < widget.steps.length; k++)
                              AnimatedContainer(
                                duration: const Duration(milliseconds: 200),
                                width: k == _i ? 16 : 6,
                                height: 6,
                                decoration: BoxDecoration(
                                  color: k <= _i ? t.colorScheme.primary : t.colorScheme.outlineVariant,
                                  borderRadius: BorderRadius.circular(3),
                                ),
                              ),
                          ],
                        ),
                        const SizedBox(height: 6),
                        Row(
                          children: [
                            if (!last)
                              Flexible(
                                child: TextButton(
                                  key: const ValueKey('tour-skip'),
                                  onPressed: () => Navigator.of(context).pop(false),
                                  child: const Text('Skip tour', maxLines: 1, overflow: TextOverflow.ellipsis),
                                ),
                              ),
                            const Spacer(),
                            if (_i > 0)
                              TextButton(
                                key: const ValueKey('tour-back'),
                                onPressed: () => _go(_i - 1),
                                child: const Text('Back'),
                              ),
                            const SizedBox(width: 4),
                            FilledButton(
                              key: const ValueKey('tour-next'),
                              autofocus: true,
                              onPressed: () => _go(_i + 1),
                              child: Text(last ? 'Done' : 'Next'),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}

/// Everything but the hole round the button
class _Outside extends CustomClipper<Path> {
  _Outside(this.hole);
  final Rect? hole;

  @override
  Path getClip(Size size) {
    final p = Path()
      ..fillType = PathFillType.evenOdd
      ..addRect(Offset.zero & size);
    final h = hole;
    if (h != null) p.addRRect(RRect.fromRectAndRadius(h, const Radius.circular(10)));
    return p;
  }

  @override
  bool shouldReclip(_Outside old) => old.hole != hole;
}

/// The outline round the button
class _Spotlight extends CustomPainter {
  _Spotlight(this.hole);
  final Rect? hole;

  @override
  void paint(Canvas canvas, Size size) {
    final h = hole;
    if (h == null) return;
    canvas.drawRRect(
      RRect.fromRectAndRadius(h, const Radius.circular(10)),
      Paint()
        ..style = PaintingStyle.stroke
        ..strokeWidth = 2.5
        ..color = const Color(0xFFE9C46A),
    );
  }

  @override
  bool shouldRepaint(_Spotlight old) => old.hole != hole;
}
