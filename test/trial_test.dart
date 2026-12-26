// Apps with a trial: the feed's trial, the time left on the card, use counted while the program is
// open, a used-up app not opened, and asking for access (lib/src/toolkit/trial.dart).
import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:survey_toolkit/src/account/account.dart';
import 'package:survey_toolkit/src/account/api.dart';
import 'package:survey_toolkit/src/screens/tools_screen.dart';
import 'package:survey_toolkit/src/state/store.dart';
import 'package:survey_toolkit/src/toolkit/detect.dart';
import 'package:survey_toolkit/src/toolkit/feed.dart';
import 'package:survey_toolkit/src/toolkit/toolkit_model.dart';
import 'package:survey_toolkit/src/toolkit/trial.dart';
import 'package:survey_toolkit/src/ui/theme.dart';

import 'fakes.dart';

Map<String, Object?> trialOf(String state, {int minutes = 60, int used = 0, String? request}) => {
  'app': 'slope',
  'state': state,
  'minutes': minutes,
  'minutesLeft': state == 'trial' ? minutes - used : 0,
  'usedMinutes': used,
  'request': request,
  'askAgainAt': null,
  'note': null,
};

void main() {
  late Directory dir;
  late FakeSite site;
  late List<List<String>> started;
  late bool running;

  setUp(() => dir = Directory.systemTemp.createTempSync('trial'));
  tearDown(() => dir.deleteSync(recursive: true));

  /// The fixture feed with a one-hour trial on Slope Calculator
  String feedWithTrial() {
    final j = jsonDecode(File('test/fixtures/feed.json').readAsStringSync()) as Map<String, Object?>;
    for (final t in j['tools']! as List) {
      if ((t as Map)['id'] == 'slope') t['trial'] = {'minutes': 60};
    }
    return jsonEncode(j);
  }

  Future<ToolkitModel> pc({Store? store, Map<String, Object?>? trial}) async {
    site = FakeSite()..feed = feedWithTrial();
    if (trial != null) site.trials['slope'] = trial;
    started = [];
    running = true;
    final s = store ?? signedInStore();
    final account = Account(Api(base: 'https://www.surveyxdigital.com', client: site.client), s);
    await account.restore();
    final exe = File('${dir.path}/SlopeCalculator.exe')..writeAsStringSync('');
    final model = ToolkitModel(
      account: account,
      store: s,
      detector: FakeDetector({'slope': Installed(version: '1.0.3', folder: dir.path, program: exe.path)}),
      start: (program, args, folder) async => started.add(args),
      isRunning: (name) async => running && name == 'SlopeCalculator.exe',
      trialTick: const Duration(milliseconds: 20),
    );
    addTearDown(model.dispose);
    await model.refresh();
    return model;
  }

  FeedTool slopeOf(ToolkitModel m) => m.tools.firstWhere((t) => t.id == 'slope');

  test('the feed\'s trial is read; a bad one and other tools have none', () {
    FeedTool? tool(Object? trial) => FeedTool.from({
      'id': 'x',
      'name': 'X',
      'platform': 'Windows',
      'page': 'https://www.surveyxdigital.com/x',
      'install': {
        'kind': 'installer',
        'registryKey': 'X',
        'exe': ['X.exe'],
      },
      'trial': trial,
    });
    expect(tool({'minutes': 60})!.trialMinutes, 60);
    expect(tool(null)!.trialMinutes, isNull);
    expect(tool({'minutes': 0})!.trialMinutes, isNull);
    expect(tool({'minutes': '60'})!.trialMinutes, isNull);
    expect(tool({'minutes': 999999})!.trialMinutes, isNull);
  });

  test('the website\'s state is read and kept; the card line says what is left', () async {
    final model = await pc(trial: trialOf('trial', used: 15));
    final slope = slopeOf(model);
    expect(model.trialOf(slope)!.minutesLeft, 45);
    expect(model.trialBlocks(slope), isFalse);
    expect(trialLine(60, model.trialOf(slope), signedIn: true), 'Trial: 45 min left of 1 h');
    expect(trialLine(null, null, signedIn: true), isNull);
    expect(trialLine(60, null, signedIn: false), contains('Sign in'));
    // kept for the next start, also offline
    site.online = false;
    final again = ToolkitModel(account: model.account, store: model.store, detector: FakeDetector({}));
    addTearDown(again.dispose);
    expect(again.trialOf(slopeOf(again))!.minutesLeft, 45);
    expect(minutesText(1440), '1 day');
    expect(minutesText(125), '2 h 5 min');
  });

  test('opening a trial app counts its use while it runs, and stops when it is closed', () async {
    final model = await pc(trial: trialOf('trial', minutes: 60));
    final slope = slopeOf(model);
    expect(await model.open(slope), isTrue);
    expect(model.counting(slope), isTrue);
    await Future<void>.delayed(const Duration(milliseconds: 90));
    expect(site.uses, isNotEmpty);
    expect(site.uses.first, {'action': 'use', 'app': 'slope', 'seconds': 1});
    running = false;
    await Future<void>.delayed(const Duration(milliseconds: 60));
    expect(model.counting(slope), isFalse);
  });

  test('when the trial is used up the program stays open, but the Toolkit won\'t open it again', () async {
    // a one-minute trial; each tick here is reported as at least a minute by the fake
    final model = await pc(trial: trialOf('trial', minutes: 1));
    final slope = slopeOf(model);
    expect(await model.open(slope), isTrue);
    await Future<void>.delayed(const Duration(milliseconds: 90));
    expect(model.trialOf(slope)!.stage, TrialStage.ended);
    expect(model.counting(slope), isFalse);
    expect(model.trialBlocks(slope), isTrue);
    expect(await model.open(slope), isFalse);
    expect(started, hasLength(1));
  });

  test('a used-up or closed app isn\'t opened; one with full access is', () async {
    var model = await pc(trial: trialOf('ended', used: 60));
    expect(await model.open(slopeOf(model)), isFalse);
    expect(started, isEmpty);

    model = await pc(trial: trialOf('locked'));
    expect(model.trialBlocks(slopeOf(model)), isTrue);
    expect(await model.open(slopeOf(model)), isFalse);

    model = await pc(trial: {...trialOf('granted'), 'minutesLeft': 60});
    expect(await model.open(slopeOf(model)), isTrue);
    expect(trialLine(60, model.trialOf(slopeOf(model)), signedIn: true), isNull);
  });

  test('signed out, a trial app isn\'t opened; tools without a trial are', () async {
    final model = await pc(store: Store.memory(), trial: trialOf('trial'));
    expect(model.trialBlocks(slopeOf(model)), isTrue);
    final traverse = model.tools.firstWhere((t) => t.id == 'traverse');
    expect(model.trialBlocks(traverse), isFalse);
  });

  test('asking for access sends the message once', () async {
    final model = await pc(trial: trialOf('ended', used: 60));
    final slope = slopeOf(model);
    expect(model.trialOf(slope)!.canAsk(DateTime.now()), isTrue);
    expect(await model.askForAccess(slope, '  Road sections for a 3-week project  '), isNull);
    expect(site.requests.single, {
      'action': 'request',
      'app': 'slope',
      'message': 'Road sections for a 3-week project',
    });
    expect(model.trialOf(slope)!.pending, isTrue);
    expect(model.trialOf(slope)!.canAsk(DateTime.now()), isFalse);
    expect(await model.askForAccess(slope, 'Road sections again please'), contains('with us already'));
  });

  test('after a "no", asking again waits until the date the website gives', () {
    final s = TrialState.from({
      ...trialOf('ended', used: 60, request: 'declined'),
      'askAgainAt': DateTime.now().add(const Duration(days: 2)).toIso8601String(),
    })!;
    expect(s.canAsk(DateTime.now()), isFalse);
    expect(s.canAsk(DateTime.now().add(const Duration(days: 3))), isTrue);
    expect(TrialState.from({'app': 'x', 'state': 'nonsense'}), isNull);
  });

  testWidgets('the card shows the time left; a used-up app asks for access', (t) async {
    late ToolkitModel model;
    await t.runAsync(() async => model = await pc(trial: trialOf('ended', used: 60)));
    final slope = slopeOf(model);
    await t.pumpWidget(
      MaterialApp(
        theme: buildTheme(Brightness.light),
        home: Scaffold(
          body: ToolCard(tool: slope, model: model),
        ),
      ),
    );
    expect(find.text('Trial used up. Ask for access to keep using it.'), findsOneWidget);
    await t.tap(find.text('Ask for access'));
    await t.pumpAndSettle();
    expect(find.text('Your trial of Slope Calculator is used up'), findsOneWidget);
    await t.tap(find.widgetWithText(FilledButton, 'Ask for access'));
    await t.pump();
    expect(find.textContaining('a sentence or two'), findsOneWidget);
    await t.enterText(find.byType(TextField), 'Road sections for a 3-week project');
    await t.runAsync(() async {
      await t.tap(find.widgetWithText(FilledButton, 'Ask for access'));
      await Future<void>.delayed(const Duration(milliseconds: 50));
    });
    await t.pumpAndSettle();
    expect(find.text('Your request is with us'), findsOneWidget);
    expect(site.requests, hasLength(1));
  });
}
