// Tools with a Mac version (Terrain & Sections) on the Toolkit for Mac: the feed's `mac` entry,
// finding the app in Applications, installing, updating and removing it in a temporary folder
// (lib/src/toolkit/detect.dart, installer.dart), and the Mac screen's buttons.
import 'dart:convert';
import 'dart:io';

import 'package:archive/archive.dart';
import 'package:crypto/crypto.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:path/path.dart' as p;
import 'package:survey_toolkit/src/screens/tools_screen.dart';
import 'package:survey_toolkit/src/toolkit/detect.dart';
import 'package:survey_toolkit/src/toolkit/feed.dart';
import 'package:survey_toolkit/src/toolkit/installer.dart';
import 'package:survey_toolkit/src/toolkit/status.dart';

import 'fakes.dart';

const appName = 'SurveyX Terrain & Sections.app';
const zipUrl =
    'https://github.com/Asjad-Mehmood/surveyx-terrain-sections-releases/releases/download/v0.3.0/SurveyXTerrainSections-mac.zip';

String plist(String version, {String exe = 'SurveyXTerrainSections'}) =>
    '''<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
  <key>CFBundleExecutable</key>
  <string>$exe</string>
  <key>CFBundleShortVersionString</key>
  <string>$version</string>
</dict></plist>''';

/// A zip as ditto makes it: the .app folder at the top
List<int> appZip(String version, {String app = appName, bool program = true}) {
  final a = Archive();
  void add(String name, String text) {
    final b = utf8.encode(text);
    a.addFile(ArchiveFile(name, b.length, b));
  }

  add('$app/Contents/Info.plist', plist(version));
  if (program) add('$app/Contents/MacOS/SurveyXTerrainSections', 'program $version');
  return ZipEncoder().encode(a)!;
}

/// Unpacks like ditto -x -k, in the test
Future<void> fakeUnpack(String zip, String folder) async {
  for (final f in ZipDecoder().decodeBytes(File(zip).readAsBytesSync())) {
    if (!f.isFile) continue;
    final out = File(p.join(folder, f.name))..parent.createSync(recursive: true);
    out.writeAsBytesSync(f.content as List<int>);
  }
}

Map<String, Object?> feedTool({String version = '0.3.0', Map<String, Object?>? mac}) => {
  'id': 'terrain-sections',
  'name': 'Terrain & Sections',
  'platform': 'Windows and Mac',
  'page': 'https://www.surveyxdigital.com/terrain-sections',
  'version': version,
  'download': {
    'url': 'https://github.com/Asjad-Mehmood/surveyx-terrain-sections-releases/releases/download/v0.3.0/SurveyXTerrainSections-Setup.exe',
    'file': 'SurveyXTerrainSections-Setup.exe',
    'size': 10,
    'sha256': 'a' * 64,
  },
  'install': {
    'kind': 'installer',
    'registryKey': 'SurveyXTerrainSections',
    'exe': ['SurveyXTerrainSections.exe'],
  },
  'mac': ?mac,
};

FeedTool terrainFor(List<int> zip, {String version = '0.3.0'}) => FeedTool.from(
  feedTool(
    version: version,
    mac: {
      'version': version,
      'url': zipUrl,
      'file': 'SurveyXTerrainSections-mac.zip',
      'size': zip.length,
      'sha256': sha256.convert(zip).toString(),
      'app': appName,
    },
  ),
)!.forMac()!;

void main() {
  group('the feed', () {
    test('a tool with a Mac version: forMac is that version, installed as a Mac app', () {
      final t = terrainFor(appZip('0.3.0'));
      expect(t.install.kind, 'mac-app');
      expect(t.install.main, appName);
      expect(t.version, '0.3.0');
      expect(t.download!.url, zipUrl);
      expect(t.platform, 'Mac');
    });

    test('a tool without one, or with a bad one, has no Mac version', () {
      expect(FeedTool.from(feedTool())!.forMac(), isNull);
      Map<String, Object?> mac(Map<String, Object?> change) => {
        'version': '0.3.0',
        'url': zipUrl,
        'file': 'x.zip',
        'size': 1,
        'sha256': 'b' * 64,
        'app': appName,
        ...change,
      };
      for (final bad in [
        {'app': '../Evil.app'},
        {'app': 'Folder/Evil.app'},
        {'app': 'NotAnApp'},
        {'url': 'https://evil.example/x.zip'},
        {'sha256': 'nope'},
        {'version': 'latest'},
      ]) {
        expect(FeedTool.from(feedTool(mac: mac(bad)))!.mac, isNull, reason: '$bad');
      }
      expect(FeedTool.from(feedTool(mac: mac({})))!.mac, isNotNull);
    });
  });

  group('on a Mac', () {
    late Directory tmp;
    late Places places;
    late Directory system;
    setUp(() {
      tmp = Directory.systemTemp.createTempSync('toolkit-mac');
      places = Places(
        localAppData: p.join(tmp.path, 'Support'),
        appData: p.join(tmp.path, 'Support'),
        applications: p.join(tmp.path, 'Applications'),
      );
      system = Directory(p.join(tmp.path, 'SystemApplications'))..createSync();
    });
    tearDown(() => tmp.deleteSync(recursive: true));

    ToolInstaller installer(List<int> zip, {Set<String> running = const {}}) {
      final detector = MacAppsDetector(places, systemApplications: system.path);
      return ToolInstaller(
        places: places,
        detector: detector,
        client: MockClient((req) async => http.Response.bytes(zip, 200)),
        isRunning: (name) async => running.contains(name),
        unpack: fakeUnpack,
        waitForInstall: const Duration(milliseconds: 1),
      );
    }

    test('reads an app\'s version and program from its Info.plist', () async {
      final d = MacAppsDetector(places, systemApplications: system.path);
      final t = terrainFor(appZip('0.3.0'));
      expect((await d.find(t)).found, isFalse);
      // one the user put in /Applications is found too
      await fakeUnpack((File(p.join(tmp.path, 'a.zip'))..writeAsBytesSync(appZip('0.2.0'))).path, system.path);
      final i = await d.find(t);
      expect(i.version, '0.2.0');
      expect(i.folder, p.join(system.path, appName));
      expect(i.program, p.join(system.path, appName, 'Contents', 'MacOS', 'SurveyXTerrainSections'));
      expect(stateOf(t, i), ToolState.updateAvailable);
      // the Windows tools aren't looked for
      expect((await d.find(FeedTool.from(feedTool())!)).found, isFalse);
      expect(plistString(plist('1.2.3'), 'CFBundleShortVersionString'), '1.2.3');
    });

    test('installs into ~/Applications, updates it in place, removes it', () async {
      final zip = appZip('0.3.0');
      final t = terrainFor(zip);
      final r = await installer(zip).install(t);
      expect(r.ok, isTrue, reason: r.message);
      expect(r.message, 'Terrain & Sections 0.3.0 is installed.');
      final app = Directory(p.join(places.applications, appName));
      expect(File(p.join(app.path, 'Contents', 'MacOS', 'SurveyXTerrainSections')).readAsStringSync(), 'program 0.3.0');
      // nothing left beside it
      expect(Directory(places.applications).listSync().map((e) => p.basename(e.path)), [appName]);

      final zip2 = appZip('0.4.0');
      final t2 = terrainFor(zip2, version: '0.4.0');
      final i = installer(zip2);
      final before = await i.detector.find(t2);
      final r2 = await i.install(t2, current: before);
      expect(r2.ok, isTrue, reason: r2.message);
      expect(r2.message, 'Terrain & Sections is updated to 0.4.0.');
      expect(File(p.join(app.path, 'Contents', 'MacOS', 'SurveyXTerrainSections')).readAsStringSync(), 'program 0.4.0');

      final now = await i.detector.find(t2);
      expect(i.cannotUninstall(t2, now), isNull);
      final gone = await i.uninstall(t2, now);
      expect(gone.ok, isTrue, reason: gone.message);
      expect(app.existsSync(), isFalse);
    });

    test('an app that is open is not replaced', () async {
      final zip = appZip('0.4.0');
      final t = terrainFor(zip, version: '0.4.0');
      await installer(appZip('0.3.0')).install(terrainFor(appZip('0.3.0')));
      final i = installer(zip, running: {'SurveyXTerrainSections'});
      final r = await i.install(t, current: await i.detector.find(t));
      expect(r.blocked, isTrue);
      expect(r.message, 'Quit Terrain & Sections first (⌘Q in it), then press Update again.');
      expect((await i.detector.find(t)).version, '0.3.0');
    });

    test('a download that isn\'t the app it says is not installed, and the old one stays', () async {
      await installer(appZip('0.3.0')).install(terrainFor(appZip('0.3.0')));
      final cases = {
        'The download holds Terrain & Sections 0.3.9, not 0.4.0. Nothing was installed.': appZip('0.3.9'),
        'The download doesn\'t hold $appName as expected. Nothing was installed.': appZip('0.4.0', app: 'Other.app'),
        'The download\'s $appName has no program inside. Nothing was installed.': appZip('0.4.0', program: false),
      };
      for (final MapEntry(key: message, value: zip) in cases.entries) {
        final t = terrainFor(zip, version: '0.4.0');
        final i = installer(zip);
        final r = await i.install(t, current: await i.detector.find(t));
        expect(r.ok, isFalse);
        expect(r.message, message);
        expect((await i.detector.find(t)).version, '0.3.0');
        expect(Directory(places.applications).listSync().map((e) => p.basename(e.path)), [appName]);
      }
      // and a download that differs from the feed's is deleted before anything is unpacked
      final t = terrainFor(appZip('0.4.0'), version: '0.4.0');
      final r = await installer(appZip('0.4.1')).install(t);
      expect(r.ok, isFalse);
      expect(r.message, anyOf(contains('SHA-256'), contains('incomplete')));
      expect(Directory(places.applications).listSync().map((e) => p.basename(e.path)), [appName]);
    });

    test('a copy in /Applications is not removed by the Toolkit', () async {
      await fakeUnpack((File(p.join(tmp.path, 'a.zip'))..writeAsBytesSync(appZip('0.3.0'))).path, system.path);
      final t = terrainFor(appZip('0.3.0'));
      final i = installer(appZip('0.3.0'));
      expect(i.cannotUninstall(t, await i.detector.find(t)), contains('not installed by the Toolkit'));
    });
  });

  test('Windows: a program whose installer names no folder is found from its uninstaller (Open works)', () async {
    // Terrain & Sections 0.3.0 writes no InstallLocation and keeps its folder under
    // HKCU\\Software\\SurveyXDigital\\TerrainSections, not HKCU\\Software\\SurveyXTerrainSections
    final tmp = Directory.systemTemp.createTempSync('toolkit-win');
    addTearDown(() => tmp.deleteSync(recursive: true));
    File(p.join(tmp.path, 'SurveyXTerrainSections.exe')).writeAsStringSync('exe');
    const key = '${WindowsDetector.uninstallRoot}\\SurveyXTerrainSections';
    final d = WindowsDetector(
      places: Places(localAppData: tmp.path, appData: tmp.path),
      registry: (k) async =>
          k == key ? {'DisplayVersion': '0.3.0', 'UninstallString': '"${p.join(tmp.path, 'Uninstall.exe')}"'} : null,
    );
    final i = await d.find(FeedTool.from(feedTool())!);
    expect(i.version, '0.3.0');
    expect(i.folder, tmp.path);
    expect(i.program, p.join(tmp.path, 'SurveyXTerrainSections.exe'));

    expect(
      folderOfUninstaller(r'"C:\Users\me\AppData\Local\Programs\T\Uninstall.exe"'),
      r'C:\Users\me\AppData\Local\Programs\T',
    );
    expect(folderOfUninstaller(r'C:\Apps\T\Uninstall.exe /S'), r'C:\Apps\T');
    expect(folderOfUninstaller('MsiExec.exe /X{123}'), isNull);
    expect(folderOfUninstaller(null), isNull);
  });

  testWidgets('the Mac screen: a tool with a Mac version can be installed; the rest as before', (t) async {
    final site = FakeSite();
    final feed = jsonDecode(site.feed) as Map<String, Object?>;
    final zip = appZip('0.3.0');
    feed['tools'] = [
      ...feed['tools']! as List,
      feedTool(
        mac: {
          'version': '0.3.0',
          'url': zipUrl,
          'file': 'SurveyXTerrainSections-mac.zip',
          'size': zip.length,
          'sha256': sha256.convert(zip).toString(),
          'app': appName,
        },
      ),
    ];
    site.feed = jsonEncode(feed);
    final installer = FakeInstaller();
    final h = Harness(
      site: site,
      store: signedInStore(),
      mac: true,
      detector: FakeDetector(const {}),
      installer: installer,
    );
    await t.pumpWidget(h.app);
    await settle(t);
    expect(find.text('Mac app'), findsOneWidget);
    expect(find.text('In the Toolkit'), findsNWidgets(5));
    expect(find.text('Needs Windows'), findsOneWidget);
    expect(find.text('Not installed'), findsOneWidget);
    expect(find.text('Install'), findsOneWidget);
    await t.ensureVisible(find.text('Install'));
    await t.pumpAndSettle();
    await t.tap(find.text('Install'));
    await settle(t);
    expect(installer.calls, ['install terrain-sections']);
    final terrain = h.model.tools.firstWhere((x) => x.id == 'terrain-sections');
    expect(worksOnMac(terrain), isTrue);
    expect(h.model.canInstall(h.model.tools.firstWhere((x) => x.id == 'excel-to-kml')), isFalse);
  });
}
