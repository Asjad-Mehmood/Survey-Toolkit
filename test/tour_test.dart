import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:survey_toolkit/src/brand.dart';
import 'package:survey_toolkit/src/ui/theme.dart';
import 'package:survey_toolkit/src/workspace/app_tour.dart';
import 'package:survey_toolkit/src/workspace/workspace_shell.dart';

import 'fakes.dart';

Future<Harness> _open(WidgetTester t, {Map<String, Object?>? seen}) async {
  t.view.physicalSize = const Size(1440, 900);
  t.view.devicePixelRatio = 1;
  addTearDown(t.view.reset);
  final store = signedInStore();
  if (seen != null) store.writeJson('tour', seen);
  final h = Harness(site: FakeSite(), store: store);
  await t.pumpWidget(
    MaterialApp(
      theme: buildTheme(Brightness.light),
      home: WorkspaceShell(
        account: h.account,
        model: h.model,
        settings: h.settings,
        views: (app, start) => FakeView(app, start),
        autoTour: true,
      ),
    ),
  );
  await settle(t);
  await t.pump(const Duration(seconds: 1));
  await t.pumpAndSettle();
  return h;
}

void main() {
  testWidgets('the first time: Home, each app, the tools, updates, help, settings, then not again', (t) async {
    final h = await _open(t);
    expect(find.text('Welcome to the $appName'), findsOneWidget);
    var n = 1;
    while (find.text('Done').evaluate().isEmpty) {
      await t.tap(find.byKey(const ValueKey('tour-next')));
      await t.pumpAndSettle();
      n++;
    }
    expect(n, greaterThanOrEqualTo(14));
    await t.tap(find.text('Done'));
    await t.pumpAndSettle();
    expect(find.byKey(const ValueKey('tour-card')), findsNothing);
    expect(tourDue(h.model.store), isFalse);
  });

  testWidgets('after an update: again with the version; Help → Take the tour', (t) async {
    await _open(t, seen: {'seen': '0.1.0'});
    expect(find.text('$appName $appVersion'), findsOneWidget);
    await t.tap(find.byKey(const ValueKey('tour-skip')));
    await t.pumpAndSettle();
    await t.tap(find.byKey(const ValueKey('workspace Help')));
    await t.pumpAndSettle();
    await t.tap(find.text('Take the tour'));
    await t.pumpAndSettle();
    expect(find.byKey(const ValueKey('tour-card')), findsOneWidget);
  });
}
