// The real Auto Drafting, as the Toolkit shows it (not a stand-in): it opens, with its own files
// found inside the Toolkit, and asks for a sign-in when there is no account to borrow.
import 'dart:convert';

import 'package:auto_draft/auto_draft.dart';
// ignore: implementation_imports
import 'package:auto_draft/src/state/store.dart';
import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:shared_preferences/shared_preferences.dart';
import 'package:survey_toolkit/src/workspace/apps.dart';
import 'package:survey_toolkit/src/workspace/workspace_shell.dart';

void main() {
  testWidgets('Auto Drafting opens inside the Toolkit', (t) async {
    SharedPreferences.setMockInitialValues({});
    t.view.physicalSize = const Size(1360, 860);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.reset);
    final app = workspaceApps.firstWhere((a) => a.id == 'auto-draft');
    await t.pumpWidget(MaterialApp(home: Scaffold(body: nativeView(app, null))));
    await t.pumpAndSettle();
    expect(find.textContaining(RegExp(r'^Your (SurveyX Digital|Excel to KML) account$')), findsOneWidget);
    expect(t.takeException(), isNull);
  });

  testWidgets('inside the Toolkit Auto Drafting finds its own files: the sample survey and every EPSG grid', (t) async {
    t.view.physicalSize = const Size(1360, 860);
    t.view.devicePixelRatio = 1;
    addTearDown(t.view.reset);
    const user = {'id': 'u1', 'email': 'asif@example.com', 'name': 'M. Asif'};
    final site = MockClient(
      (req) async => switch (req.url.path) {
        '/api/toolkit/app-code/redeem' => http.Response(jsonEncode({'user': user, 'token': 't3'}), 200),
        '/api/auth/me' => http.Response(jsonEncode({'user': user}), 200),
        _ => http.Response('{}', 200),
      },
    );
    await t.pumpWidget(
      MaterialApp(
        home: Scaffold(
          body: AutoDraftView(
            store: Store.memory(),
            client: site,
            dropFiles: false,
            autoTour: false,
            signinCode: () async => 'a' * 64,
          ),
        ),
      ),
    );
    await t.pumpAndSettle();
    await t.tap(find.text('Try the sample survey'));
    await t.pumpAndSettle();
    await t.tap(find.text('Draw it'));
    await t.pumpAndSettle();
    // the tools added since: sections and the coordinate system on the bar
    expect(find.text('Section'), findsOneWidget);
    await t.tap(find.byKey(const ValueKey('crs-button')));
    await t.pumpAndSettle();
    await t.runAsync(() => Future<void>.delayed(const Duration(milliseconds: 400)));
    await t.enterText(find.byKey(const ValueKey('crs-search')), '24379');
    await t.pumpAndSettle();
    expect(find.textContaining('India zone IIa'), findsWidgets);
    expect(find.textContaining('couldn\'t be read'), findsNothing);
  });
}
