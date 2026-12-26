// A fake exceltokml.com and a PC with some tools, shared by the app tests and the screenshots.
import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:survey_toolkit/src/account/account.dart';
import 'package:survey_toolkit/src/account/api.dart';
import 'package:survey_toolkit/src/app.dart';
import 'package:survey_toolkit/src/roadpro/roadpro_pc.dart';
import 'package:survey_toolkit/src/state/store.dart';
import 'package:survey_toolkit/src/toolkit/detect.dart';
import 'package:survey_toolkit/src/toolkit/feed.dart';
import 'package:survey_toolkit/src/toolkit/installer.dart';
import 'package:survey_toolkit/src/toolkit/toolkit_model.dart';
import 'package:survey_toolkit/src/ui/settings.dart';
import 'package:survey_toolkit/src/update/background.dart';
import 'package:survey_toolkit/src/workspace/app_view.dart';
import 'package:survey_toolkit/src/workspace/apps.dart';

/// A fake exceltokml.com
class FakeSite {
  bool online = true;
  bool tester = true;
  bool tokenGood = true;
  final reports = <Map<String, Object?>>[];
  final handoffs = <String>[];
  final appCodes = <String>[];
  bool appCodeWorks = true;
  bool handoffWorks = true;
  String feed = File('test/fixtures/feed.json').readAsStringSync();
  bool roadproInfo = true;

  /// /api/toolkit/access: each trial app's state for the account (the website's AccessView)
  final trials = <String, Map<String, Object?>>{};
  final uses = <Map<String, Object?>>[];
  final requests = <Map<String, Object?>>[];

  late final client = MockClient((req) async {
    if (!online) throw http.ClientException('offline');
    final path = req.url.path;
    final authed = req.headers['Authorization'] == 'Bearer tok' && tokenGood;
    http.Response json(Object body, [int status = 200]) =>
        http.Response(jsonEncode(body), status, headers: {'content-type': 'application/json'});
    switch (path) {
      case '/api/auth/me':
        return authed ? json({'user': user}) : json({'error': 'Sign in'}, 401);
      case '/api/auth/login':
        final b = jsonDecode(req.body) as Map;
        return b['password'] == 'right'
            ? json({'user': user, 'token': 'tok'})
            : json({'error': 'Wrong email or password.'}, 401);
      case '/api/toolkit/me':
        if (!authed) return json({'error': 'Sign in'}, 401);
        return json({
          'success': true,
          'tester': tester,
          'admin': false,
          if (!tester) 'message': 'The Survey Toolkit isn\'t open to this account just now. Please try again later.',
        });
      case '/api/toolkit/roadpro':
        if (!roadproInfo) return json({'error': 'down'}, 503);
        return json({
          'schema': 1,
          'version': '3.6.1',
          'commands': [
            {'short': 'RDP', 'full': 'ROADPRO', 'text': 'Build a complete road from a centre line (the main command)'},
            {'short': 'RDJ', 'full': 'ROADJUNCTION', 'text': 'Junction / tie-in: join a new road'},
            {'short': 'RDT', 'full': 'ROADTAPER', 'text': 'Road taper: wider or narrower between two chainages'},
            {'short': 'bad cmd', 'full': 'X', 'text': 'left out: not a command name'},
          ],
          'keys': [
            {'key': 'U', 'text': 'Undo the whole road in one step'},
          ],
          'links': {
            'page': 'https://www.surveyxdigital.com/roadpro',
            'guide': 'https://www.surveyxdigital.com/roadpro/RoadPro_User_Guide.pdf',
            'shortcuts': 'http://evil.example/x.xlsx',
          },
        });
      case '/api/toolkit/feed':
        return http.Response(feed, 200, headers: {'content-type': 'application/json'});
      case '/api/toolkit/handoff':
        if (!authed) return json({'error': 'Sign in'}, 401);
        if (!handoffWorks) return json({'error': 'Couldn\'t start the sign-in.'}, 500);
        handoffs.add((jsonDecode(req.body) as Map)['next'] as String);
        return json({'success': true, 'url': 'https://www.surveyxdigital.com/api/toolkit/handoff?code=${'c' * 64}'});
      case '/api/toolkit/app-code':
        if (!authed) return json({'error': 'Sign in'}, 401);
        if (!appCodeWorks) return json({'error': 'Couldn\'t start the sign-in.'}, 500);
        appCodes.add((jsonDecode(req.body) as Map)['app'] as String);
        return json({'success': true, 'code': 'a' * 64, 'expiresIn': 60});
      case '/api/toolkit/event':
        if (!authed) return json({'error': 'Sign in'}, 401);
        reports.add(jsonDecode(req.body) as Map<String, Object?>);
        return json({'success': true});
      case '/api/toolkit/access':
        if (!authed) return json({'error': 'Sign in'}, 401);
        if (req.method == 'GET') return json({'apps': trials.values.toList()});
        final b = jsonDecode(req.body) as Map<String, Object?>;
        final t = trials[b['app']];
        if (t == null) return json({'error': 'That app has no trial: it\'s free to use.'}, 404);
        if (b['action'] == 'use') {
          uses.add(b);
          final used = (t['usedMinutes']! as int) + ((b['seconds']! as int) / 60).ceil();
          final left = math.max(0, (t['minutes']! as int) - used);
          t
            ..['usedMinutes'] = used
            ..['minutesLeft'] = left;
          if (left == 0 && t['state'] == 'trial') t['state'] = 'ended';
          return json(t);
        }
        if (t['request'] == 'pending') {
          return json({'error': 'Your request is with us already. We\'ll email you when it\'s decided.'}, 409);
        }
        requests.add(b);
        t['request'] = 'pending';
        return json(t);
      case '/api/auth/logout':
        return json({'success': true});
    }
    return json({'error': 'not found'}, 404);
  });

  static const user = {'id': 'u1', 'email': 'tester@example.com', 'name': 'Test Surveyor'};
}

/// AutoCAD and RoadPro Hub on a pretend PC; records what was started
class FakeRoadProPc implements RoadProPc {
  FakeRoadProPc({List<AutocadProduct>? autocads, this.hubExe, this.starts = true})
    : list =
          autocads ??
          const [
            AutocadProduct(
              name: 'Autodesk Civil 3D 2024',
              release: 'R24.3',
              year: 2024,
              folder: r'C:\Program Files\Autodesk\AutoCAD 2024',
            ),
            AutocadProduct(name: 'AutoCAD 2012', release: 'R18.2', year: 2012, folder: r'C:\ACAD2012'),
          ];
  final List<AutocadProduct> list;
  final String? hubExe;
  final bool starts;
  final started = <String>[];

  @override
  Future<List<AutocadProduct>> autocads() async => list;
  @override
  Future<String?> hub() async => hubExe;
  @override
  Future<bool> start(String exe, [List<String> args = const []]) async {
    started.add(exe);
    return starts;
  }
}

class FakeDetector implements Detector {
  FakeDetector(this.found, {this.autocad = true});
  final Map<String, Installed> found;
  final bool autocad;
  @override
  Future<Installed> find(FeedTool tool) async => found[tool.id] ?? Installed.none;
  @override
  Future<bool> hasAutocad() async => autocad;
}

/// Excel to KML one version behind, Slope Calculator up to date with a program to open, the
/// others not installed, no AutoCAD
FakeDetector typicalPc() => FakeDetector({
  'excel-to-kml': const Installed(version: '4.3.1', folder: r'C:\X', program: r'C:\X\ExcelToKML.exe'),
  'slope': const Installed(version: '1.0.3', folder: r'C:\S', program: r'C:\S\SlopeCalculator.exe'),
}, autocad: false);

/// Installs nothing: answers what the test sets, when the test says (via [gate])
class FakeInstaller extends ToolInstaller {
  FakeInstaller({Detector? detector})
    : super(
        places: Places(localAppData: 'L', appData: 'R'),
        detector: detector ?? FakeDetector(const {}),
      );

  JobResult next = const JobResult.done('Done.');
  Completer<void>? gate;
  final calls = <String>[];

  @override
  Future<JobResult> install(FeedTool t, {Installed? current, void Function(JobProgress)? onProgress}) async {
    calls.add('install ${t.id}');
    onProgress?.call(const JobProgress('Downloading', 0.42));
    await gate?.future;
    return next;
  }

  @override
  Future<JobResult> uninstall(FeedTool t, Installed current) async {
    calls.add('uninstall ${t.id}');
    await gate?.future;
    return next;
  }

  @override
  String? cannotUninstall(FeedTool t, Installed i) => i.found ? null : 'not installed';

  @override
  void log(String line) {}
}

/// Stands in for WebView2: shows the address it was opened at
class FakeView implements AppViewHandle {
  FakeView(this.app, Future<String> Function() start) {
    start().then((u) {
      started = u;
      _state.value = AppViewState(loading: false, url: u);
    });
  }
  final WorkspaceApp app;
  String? started;
  bool forgot = false;
  bool disposed = false;
  final _state = ValueNotifier(const AppViewState());

  @override
  ValueListenable<AppViewState> get state => _state;

  @override
  Widget build(BuildContext context) => ValueListenableBuilder(
    valueListenable: _state,
    builder: (context, s, _) => Center(child: Text('Showing ${s.url ?? '…'}')),
  );

  @override
  Future<void> back() async {}
  @override
  Future<void> reload() async {}
  @override
  Future<void> forget() async => forgot = true;
  @override
  void dispose() => disposed = true;
}

class Harness {
  Harness({
    required this.site,
    required this.store,
    Detector? detector,
    ToolInstaller? installer,
    bool lookOnly = false,
    this.realNative,
    this.mac = false,
  }) {
    background = Background(tray: tray, startup: startup);
    account = Account(Api(base: 'https://www.surveyxdigital.com', client: site.client), store);
    this.installer = lookOnly ? null : installer ?? (mac ? null : FakeInstaller());
    model = ToolkitModel(
      account: account,
      store: store,
      detector: detector ?? (mac ? const NoProgramsDetector() : typicalPc()),
      installer: this.installer,
      windowsPrograms: !mac,
    );
    settings = AppSettings(store);
  }
  late final ToolInstaller? installer;

  /// The Toolkit for Mac: no Windows programs; an installer only when the test gives one
  final bool mac;

  /// The real programs that are part of the Toolkit instead of stand-ins (screenshots)
  final NativeViewFactory? realNative;

  /// The Toolkit's own apps shown (Project Folder Manager), in order
  final natives = <String>[];
  final nativeAccounts = <Account?>[];
  Widget _native(WorkspaceApp app, Account? account) {
    natives.add(app.id);
    nativeAccounts.add(account);
    return Center(child: Text('${app.name} runs here'));
  }

  /// The app windows opened, in order
  final views = <FakeView>[];
  AppViewHandle _view(WorkspaceApp app, Future<String> Function() start) {
    final v = FakeView(app, start);
    views.add(v);
    return v;
  }

  final FakeSite site;
  final Store store;
  late final Account account;
  late final ToolkitModel model;
  late final AppSettings settings;
  final roadproPc = FakeRoadProPc(hubExe: r'C:\Users\me\AppData\Local\Programs\RoadPro Hub\RoadProHub.exe');
  final tray = FakeTray();
  final startup = FakeStartup();
  late final Background background;

  // no self-update check: on Windows it would leave its timer running after the test
  Widget get app => ToolkitApp(
    account: account,
    model: model,
    settings: settings,
    checkUpdates: false,
    views: _view,
    native: realNative ?? _native,
    roadproPc: mac ? const NoAutocadPc() : roadproPc,
    background: background,
  );
}

/// A store as if this account signed in on this PC before
Store signedInStore({String beta = 'tester'}) {
  final s = Store.memory();
  s.writeJson('account', {'token': 'tok', 'user': FakeSite.user, 'beta': beta});
  return s;
}

Future<void> settle(WidgetTester t) async {
  for (var i = 0; i < 20; i++) {
    await t.pump(const Duration(milliseconds: 100));
  }
}

/// The tray icon: what it was asked to do
class FakeTray implements Tray {
  final notes = <String>[];
  bool? kept;
  void Function()? checkNow;
  bool removed = false;

  @override
  Future<void> start() async {}
  @override
  Future<void> keepInTray(bool on) async => kept = on;
  @override
  Future<void> notify(String title, String text) async => notes.add('$title: $text');
  @override
  Future<void> remove() async => removed = true;
  @override
  set onCheckNow(void Function()? f) => checkNow = f;
}

/// The Run value, in memory
class FakeStartup implements StartWithWindows {
  bool on = false;
  bool works = true;
  final sets = <bool>[];

  @override
  Future<bool> isOn() async => on;
  @override
  Future<bool> set(bool v) async {
    sets.add(v);
    if (works) on = v;
    return works;
  }
}
