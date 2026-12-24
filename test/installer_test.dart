// Installing, updating and removing (lib/src/toolkit/installer.dart) in a temporary folder, with
// a fake website, a fake registry and fake installers: every way a job can go.
import 'dart:convert';
import 'dart:io';

import 'package:archive/archive.dart';
import 'package:crypto/crypto.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:path/path.dart' as p;
import 'package:survey_toolkit/src/cli.dart';
import 'package:survey_toolkit/src/toolkit/detect.dart';
import 'package:survey_toolkit/src/toolkit/feed.dart';
import 'package:survey_toolkit/src/toolkit/installer.dart';

List<int> zipOf(Map<String, String> files) {
  final a = Archive();
  files.forEach((name, text) {
    final bytes = utf8.encode(text);
    a.addFile(ArchiveFile(name, bytes.length, bytes));
  });
  return ZipEncoder().encode(a)!;
}

String shaOf(List<int> b) => sha256.convert(b).toString();

const roadproUrl = 'https://www.surveyxdigital.com/roadpro/RoadPro.zip';
const pfmUrl = 'https://www.surveyxdigital.com/project-folder-manager/Project_Folder_Manager.zip';
const slopeUrl =
    'https://github.com/Asjad-Mehmood/Slope-calculator-/releases/download/v1.0.3/SlopeCalculator-Setup.exe';

List<int> roadproZip(String v) => zipOf({
  'RoadPro.lsp': ';;;====\n;;;  RoadPro.lsp\n;;;  Version : $v      Date : 1-Nov-2026\n(defun c:rdp ())\n',
  'RP_PAVER.pat': '*RP_PAVER\n',
  'README.txt': 'RoadPro $v\n',
});

List<int> pfmZip(String v) => zipOf({
  'Project_Folder_Manager.exe': 'exe $v',
  'Project_Folder_Manager.hta': '<html>\n/*\n   PROJECT FOLDER MANAGER  v$v\n*/\n</html>',
  'READ_ME.txt': 'v$v',
  'dashboard_icon.ico': 'ico',
});

final slopeSetup = utf8.encode('pretend SlopeCalculator-Setup.exe 1.0.3');

FeedTool roadpro(List<int> zip, {String version = '3.5', String? sha, int? size}) => FeedTool(
  id: 'roadpro',
  name: 'RoadPro',
  platform: 'AutoCAD plugin',
  page: 'https://www.surveyxdigital.com/roadpro',
  version: version,
  download: FeedDownload(url: roadproUrl, file: 'RoadPro.zip', size: size ?? zip.length, sha256: sha ?? shaOf(zip)),
  install: builtInTools[1].install,
);

/// Project Folder Manager as a zip, as the Toolkit installed 6.2 and earlier
FeedTool pfm(List<int> zip, {String version = '6.3'}) => FeedTool(
  id: 'folder-manager',
  name: 'Project Folder Manager',
  platform: 'Windows',
  page: 'https://www.surveyxdigital.com/project-folder-manager',
  version: version,
  download: FeedDownload(url: pfmUrl, file: 'Project_Folder_Manager.zip', size: zip.length, sha256: shaOf(zip)),
  install: folderManagerZip,
);

const pfm7Url =
    'https://github.com/Asjad-Mehmood/Project-manager/releases/download/v7.0.0/ProjectFolderManager-Setup.exe';
final pfm7Setup = utf8.encode('pretend ProjectFolderManager-Setup.exe 7.0.0');

/// Project Folder Manager 7: a program with an installer
FeedTool pfm7() => FeedTool(
  id: 'folder-manager',
  name: 'Project Folder Manager',
  platform: 'Windows',
  page: 'https://www.surveyxdigital.com/project-folder-manager',
  version: '7.0.0',
  download: FeedDownload(
    url: pfm7Url,
    file: 'ProjectFolderManager-Setup.exe',
    size: pfm7Setup.length,
    sha256: shaOf(pfm7Setup),
  ),
  install: builtInTools[3].install,
);

FeedTool slope({String version = '1.0.3', String? sha}) => FeedTool(
  id: 'slope',
  name: 'Slope Calculator',
  platform: 'Web app and Windows',
  page: 'https://www.surveyxdigital.com/slope-calculation',
  version: version,
  download: FeedDownload(
    url: slopeUrl,
    file: 'SlopeCalculator-Setup.exe',
    size: slopeSetup.length,
    sha256: sha ?? shaOf(slopeSetup),
  ),
  install: builtInTools[4].install,
);

/// A PC in a temporary folder with a fake registry and fake running programs
class FakePc {
  FakePc() : root = Directory.systemTemp.createTempSync('toolkit-test-') {
    places = Places(localAppData: p.join(root.path, 'Local'), appData: p.join(root.path, 'Roaming'));
    detector = WindowsDetector(places: places, registry: (key) async => registry[key]);
  }
  final Directory root;
  late final Places places;
  late final WindowsDetector detector;
  final registry = <String, Map<String, String>>{};
  final running = <String>{};
  final runs = <List<String>>[];
  final shortcuts = <String>[];
  final served = <String, List<int>>{};

  /// What the fake installer does when run
  int Function(String exe, List<String> args) onRun = (_, _) => 0;

  String get slopeFolder => p.join(places.localAppData, 'SlopeCalculator');
  String get pfm7Folder => p.join(places.localAppData, 'ProjectFolderManager');
  static const pfm7Key = '${WindowsDetector.uninstallRoot}\\ProjectFolderManager';

  /// What Project Folder Manager 7's installer leaves: its folder and its entry in Settings → Apps
  void installPfm7() {
    Directory(pfm7Folder).createSync(recursive: true);
    File(p.join(pfm7Folder, 'ProjectFolderManager.exe')).writeAsStringSync('exe');
    File(p.join(pfm7Folder, 'Uninstall.exe')).writeAsStringSync('uninstall');
    registry[pfm7Key] = {'DisplayVersion': '7.0.0', 'InstallLocation': pfm7Folder};
  }

  /// A 6.2 copy the Toolkit unzipped, with its settings and its Start menu shortcut
  void oldPfm(String folder) {
    Directory(folder).createSync(recursive: true);
    pfmZip('6.2');
    for (final n in folderManagerZip.files) {
      File(p.join(folder, n)).writeAsStringSync(n.endsWith('.hta') ? 'PROJECT FOLDER MANAGER  v6.2' : 'x');
    }
    File(p.join(folder, 'Project_Folder_Manager_config.txt')).writeAsStringSync('D:\\Projects');
    Directory(places.startMenu).createSync(recursive: true);
    File(p.join(places.startMenu, 'Project Folder Manager.lnk')).writeAsStringSync('lnk');
  }

  static const slopeKey = '${WindowsDetector.uninstallRoot}\\SlopeCalculator';

  void installSlope(String version) {
    Directory(slopeFolder).createSync(recursive: true);
    File(p.join(slopeFolder, 'SlopeCalculator.exe')).writeAsStringSync('exe');
    File(p.join(slopeFolder, 'Uninstall.exe')).writeAsStringSync('uninstall');
    registry[slopeKey] = {'DisplayVersion': version, 'InstallLocation': slopeFolder};
  }

  /// Answers with what [served] holds for the address, else 404
  MockClient servedClient() {
    return MockClient((req) async {
      final b = served[req.url.toString()];
      return b == null ? http.Response('not found', 404) : http.Response.bytes(b, 200);
    });
  }

  ToolInstaller installer({Detector? detector, http.Client? client}) => ToolInstaller(
    places: places,
    detector: detector ?? this.detector,
    client: client ?? servedClient(),
    run: (exe, args) async {
      runs.add([exe, ...args]);
      return onRun(exe, args);
    },
    isRunning: (name) async => running.contains(name),
    shortcut: ({required link, required target, required folder}) async => shortcuts.add('$link -> $target'),
    waitForUninstall: const Duration(seconds: 2),
    waitForInstall: const Duration(seconds: 2),
  );

  void dispose() => root.deleteSync(recursive: true);
}

void main() {
  late FakePc pc;
  setUp(() => pc = FakePc());
  tearDown(() => pc.dispose());

  group('what is trusted', () {
    test('downloads only from the website and the owner\'s GitHub releases, over HTTPS', () {
      expect(isAllowedDownload(roadproUrl), isTrue);
      expect(isAllowedDownload(slopeUrl), isTrue);
      expect(isAllowedDownload('https://github.com/someone-else/x/releases/download/v1/x.exe'), isFalse);
      expect(isAllowedDownload('https://github.com/Asjad-Mehmood/x/archive/main.zip'), isFalse);
      expect(isAllowedDownload('http://www.exceltokml.com/roadpro/RoadPro.zip'), isFalse);
      expect(isAllowedDownload('https://exceltokml.com.evil.example/x.zip'), isFalse);
      expect(isAllowedDownload('https://surveyxdigital.com.evil.example/x.zip'), isFalse);
      expect(isAllowedDownload('https://www.surveyxdigital.com/roadpro/RoadPro.zip'), isTrue);
    });

    test('reads tasklist output', () {
      const out = '"ExcelToKML.exe","4120","Console","1","52,344 K"\r\n';
      expect(tasklistHas(out, 'ExcelToKML.exe'), isTrue);
      expect(tasklistHas(out, 'exceltokml.exe'), isTrue);
      expect(tasklistHas('INFO: No tasks are running which match the specified criteria.', 'ExcelToKML.exe'), isFalse);
    });
  });

  group('RoadPro as an AutoCAD bundle', () {
    test('installs: the plugin, its hatch, and a PackageContents.xml that loads it at start-up', () async {
      final zip = roadproZip('3.5');
      pc.served[roadproUrl] = zip;
      final r = await pc.installer().install(roadpro(zip));
      expect(r.ok, isTrue, reason: r.message);
      expect(r.message, 'RoadPro 3.5 is installed.');
      final b = pc.places.roadproBundle;
      expect(File(p.join(b, 'Contents', 'RoadPro.lsp')).existsSync(), isTrue);
      expect(File(p.join(b, 'Contents', 'RP_PAVER.pat')).existsSync(), isTrue);
      final xml = File(p.join(b, 'PackageContents.xml')).readAsStringSync();
      expect(xml, contains('AppVersion="3.5"'));
      expect(xml, contains('ModuleName="./Contents/RoadPro.lsp"'));
      expect(xml, contains('LoadOnAutoCADStartup="True"'));
      expect(xml, contains('SeriesMin="R19.1"'));
      expect((await pc.detector.find(roadpro(zip))).version, '3.5');
      // the download is not left behind
      expect(Directory(pc.places.downloads).listSync(), isEmpty);
    });

    test('AutoCAD open: refused with "close AutoCAD first", nothing changed', () async {
      final old = roadproZip('3.4'), fresh = roadproZip('3.5');
      pc.served[roadproUrl] = old;
      await pc.installer().install(roadpro(old, version: '3.4'));
      pc.served[roadproUrl] = fresh;
      pc.running.add('acad.exe');
      final current = await pc.detector.find(roadpro(fresh));
      final r = await pc.installer().install(roadpro(fresh), current: current);
      expect(r.ok, isFalse);
      expect(r.message, contains('Close AutoCAD and Civil 3D first'));
      expect((await pc.detector.find(roadpro(fresh))).version, '3.4');
      // closed: the update goes through
      pc.running.remove('acad.exe');
      final again = await pc.installer().install(roadpro(fresh), current: current);
      expect(again.message, 'RoadPro is updated to 3.5.');
    });

    test('updates in place, with nothing left over from the swap', () async {
      final old = roadproZip('3.4'), fresh = roadproZip('3.5');
      pc.served[roadproUrl] = old;
      await pc.installer().install(roadpro(old, version: '3.4'));
      pc.served[roadproUrl] = fresh;
      final current = await pc.detector.find(roadpro(fresh));
      final r = await pc.installer().install(roadpro(fresh), current: current);
      expect(r.message, 'RoadPro is updated to 3.5.');
      expect(Directory('${pc.places.roadproBundle}.old').existsSync(), isFalse);
      expect(Directory('${pc.places.roadproBundle}.new').existsSync(), isFalse);
    });

    test('a download that doesn\'t match its SHA-256 is deleted and nothing is installed', () async {
      final zip = roadproZip('3.5');
      pc.served[roadproUrl] = zip;
      final r = await pc.installer().install(roadpro(zip, sha: 'a' * 64));
      expect(r.ok, isFalse);
      expect(r.message, contains('SHA-256'));
      expect(Directory(pc.places.roadproBundle).existsSync(), isFalse);
      expect(Directory(pc.places.downloads).listSync(), isEmpty);
    });

    test('an incomplete download is refused', () async {
      final zip = roadproZip('3.5');
      pc.served[roadproUrl] = zip.sublist(0, zip.length - 10);
      final r = await pc.installer().install(roadpro(zip));
      expect(r.ok, isFalse);
      expect(r.message, contains('incomplete'));
      expect(Directory(pc.places.roadproBundle).existsSync(), isFalse);
    });

    test('a connection dropped part-way leaves no .part file and says so in plain words', () async {
      final zip = roadproZip('3.5');
      Stream<List<int>> halfThenReset() async* {
        yield zip.sublist(0, zip.length ~/ 2);
        throw const SocketException('Connection reset by peer');
      }

      final dropping = MockClient.streaming(
        (req, _) async => http.StreamedResponse(halfThenReset(), 200, contentLength: zip.length),
      );
      final r = await pc.installer(client: dropping).install(roadpro(zip));
      expect(r.ok, isFalse);
      expect(r.message, contains('Check the internet connection'));
      expect(r.message, isNot(contains('SocketException')));
      expect(Directory(pc.places.roadproBundle).existsSync(), isFalse);
      expect(Directory(pc.places.downloads).listSync(), isEmpty, reason: 'no .part file left behind');
    });

    test('a zip without the expected files is refused', () async {
      final zip = zipOf({'README.txt': 'nothing else'});
      pc.served[roadproUrl] = zip;
      final r = await pc.installer().install(roadpro(zip));
      expect(r.ok, isFalse);
      expect(r.message, contains('missing RoadPro.lsp'));
      expect(Directory(pc.places.roadproBundle).existsSync(), isFalse);
    });

    test('a file inside the zip can\'t escape its folder', () async {
      final zip = zipOf({
        '../../evil.lsp': 'x',
        'RoadPro.lsp': ';;; Version : 3.5',
        'RP_PAVER.pat': 'p',
        'README.txt': 'r',
      });
      pc.served[roadproUrl] = zip;
      final r = await pc.installer().install(roadpro(zip));
      expect(r.ok, isTrue, reason: r.message);
      expect(File(p.join(pc.root.path, 'evil.lsp')).existsSync(), isFalse);
      expect(File(p.join(pc.places.roadproBundle, 'Contents', 'evil.lsp')).existsSync(), isFalse);
    });

    test('uninstall removes the bundle', () async {
      final zip = roadproZip('3.5');
      pc.served[roadproUrl] = zip;
      await pc.installer().install(roadpro(zip));
      final r = await pc.installer().uninstall(roadpro(zip), await pc.detector.find(roadpro(zip)));
      expect(r.ok, isTrue, reason: r.message);
      expect(Directory(pc.places.roadproBundle).existsSync(), isFalse);
    });
  });

  group('Project Folder Manager', () {
    test('installs into the Toolkit\'s folder with a Start menu shortcut', () async {
      final zip = pfmZip('6.3');
      pc.served[pfmUrl] = zip;
      final r = await pc.installer().install(pfm(zip));
      expect(r.ok, isTrue, reason: r.message);
      expect(File(p.join(pc.places.folderManager, 'Project_Folder_Manager.hta')).existsSync(), isTrue);
      expect(pc.shortcuts.single, contains('Project Folder Manager.lnk'));
      expect(pc.shortcuts.single, endsWith('Project_Folder_Manager.exe'));
    });

    test('an update keeps the user\'s settings file', () async {
      pc.served[pfmUrl] = pfmZip('6.2');
      await pc.installer().install(pfm(pfmZip('6.2'), version: '6.2'));
      final config = File(p.join(pc.places.folderManager, 'Project_Folder_Manager_config.txt'))
        ..writeAsStringSync('ROOT=D:\\Projects');
      final zip = pfmZip('6.3');
      pc.served[pfmUrl] = zip;
      final r = await pc.installer().install(pfm(zip), current: await pc.detector.find(pfm(zip)));
      expect(r.message, 'Project Folder Manager is updated to 6.3.');
      expect(config.readAsStringSync(), 'ROOT=D:\\Projects');
    });

    test('a copy the user unzipped is updated where it is, without a shortcut', () async {
      final own = Directory(p.join(pc.root.path, 'D', 'PFM'))..createSync(recursive: true);
      File(p.join(own.path, 'Project_Folder_Manager.hta')).writeAsStringSync('PROJECT FOLDER MANAGER  v6.2');
      // the app's detector knows the folder the user chose
      final detector = WindowsDetector(
        places: pc.places,
        folderManagerFolder: () => own.path,
        registry: (_) async => null,
      );
      final zip = pfmZip('6.3');
      pc.served[pfmUrl] = zip;
      final r = await pc.installer(detector: detector).install(pfm(zip), current: await detector.find(pfm(zip)));
      expect(r.ok, isTrue, reason: r.message);
      expect(File(p.join(own.path, 'Project_Folder_Manager.hta')).readAsStringSync(), contains('v6.3'));
      expect(Directory(pc.places.folderManager).existsSync(), isFalse);
      expect(pc.shortcuts, isEmpty);
    });

    test('open: nothing is done', () async {
      pc.running.add('Project_Folder_Manager.exe');
      final r = await pc.installer().install(pfm(pfmZip('6.3')));
      expect(r.blocked, isTrue);
      expect(r.message, 'Close Project Folder Manager first, then press Install again.');
      expect(Directory(pc.places.folderManager).existsSync(), isFalse);
    });

    test('uninstall removes the program files and keeps the settings file', () async {
      final zip = pfmZip('6.3');
      pc.served[pfmUrl] = zip;
      await pc.installer().install(pfm(zip));
      File(p.join(pc.places.folderManager, 'Project_Folder_Manager_config.txt')).writeAsStringSync('x');
      final r = await pc.installer().uninstall(pfm(zip), await pc.detector.find(pfm(zip)));
      expect(r.message, 'Project Folder Manager is removed. Your settings file is kept for next time.');
      expect(File(p.join(pc.places.folderManager, 'Project_Folder_Manager.hta')).existsSync(), isFalse);
      expect(File(p.join(pc.places.folderManager, 'Project_Folder_Manager_config.txt')).existsSync(), isTrue);
    });

    test('a copy the Toolkit didn\'t install is not removed by it', () async {
      final why = pc.installer().cannotUninstall(
        pfm(pfmZip('6.3')),
        const Installed(version: '6.2', folder: r'D:\Mine'),
      );
      expect(why, contains('was not installed by the Toolkit'));
    });
  });

  group('Project Folder Manager 7, with an installer', () {
    setUp(() {
      pc.served[pfm7Url] = pfm7Setup;
      pc.onRun = (exe, args) {
        if (p.basename(exe) == 'ProjectFolderManager-Setup.exe') pc.installPfm7();
        return 0;
      };
    });

    test('found by its entry in Settings → Apps', () async {
      expect((await pc.detector.find(pfm7())).found, isFalse);
      pc.installPfm7();
      final i = await pc.detector.find(pfm7());
      expect(i.version, '7.0.0');
      expect(i.oldCopy, isFalse);
      expect(i.program, p.join(pc.pfm7Folder, 'ProjectFolderManager.exe'));
    });

    test('a 6.2 copy is found as an old copy, so the update to 7 is offered', () async {
      pc.oldPfm(pc.places.folderManager);
      final i = await pc.detector.find(pfm7());
      expect(i.version, '6.2');
      expect(i.oldCopy, isTrue);
      expect(i.note, contains('old version 6.2'));
      expect(pc.installer().cannotUninstall(pfm7(), i), contains('Press Update'));
    });

    test('a new install runs the official installer silently', () async {
      final r = await pc.installer().install(pfm7());
      expect(r.ok, isTrue, reason: r.message);
      expect(r.message, 'Project Folder Manager 7.0.0 is installed.');
      expect(pc.runs.single.skip(1), ['/S']);
    });

    test('with quiet install switches in the feed, the installer runs with them', () async {
      final t = pfm7();
      final quiet = FeedTool(
        id: t.id,
        name: t.name,
        platform: t.platform,
        page: t.page,
        version: t.version,
        download: t.download,
        install: const InstallInfo(
          kind: 'installer',
          registryKey: 'ProjectFolderManager',
          exe: ['ProjectFolderManager.exe'],
          quietArgs: ['/S', '/NOLAUNCH'],
        ),
      );
      final r = await pc.installer().install(quiet);
      expect(r.ok, isTrue, reason: r.message);
      expect(pc.runs.single.skip(1), ['/S', '/NOLAUNCH']);
    });

    test(
      'the update over the Toolkit\'s 6.2 copy removes that copy and its shortcut, and keeps the settings',
      () async {
        pc.oldPfm(pc.places.folderManager);
        final r = await pc.installer().install(pfm7(), current: await pc.detector.find(pfm7()));
        expect(r.ok, isTrue, reason: r.message);
        expect(r.message, 'Project Folder Manager is updated to 7.0.0.');
        for (final n in folderManagerZip.files) {
          expect(File(p.join(pc.places.folderManager, n)).existsSync(), isFalse, reason: n);
        }
        expect(File(p.join(pc.places.folderManager, 'Project_Folder_Manager_config.txt')).existsSync(), isTrue);
        expect(Directory(pc.places.startMenu).existsSync(), isFalse);
        expect((await pc.detector.find(pfm7())).oldCopy, isFalse);
      },
    );

    test('a 6.2 copy the user unzipped elsewhere is left as it is', () async {
      final own = p.join(pc.root.path, 'D', 'PFM');
      pc.oldPfm(own);
      final detector = WindowsDetector(
        places: pc.places,
        folderManagerFolder: () => own,
        registry: (key) async => pc.registry[key],
      );
      final current = await detector.find(pfm7());
      expect(current.oldCopy, isTrue);
      final r = await pc.installer(detector: detector).install(pfm7(), current: current);
      expect(r.ok, isTrue, reason: r.message);
      expect(File(p.join(own, 'Project_Folder_Manager.hta')).existsSync(), isTrue);
    });

    test('the open 6.2 program blocks the update', () async {
      pc.oldPfm(pc.places.folderManager);
      pc.running.add('Project_Folder_Manager.exe');
      final r = await pc.installer().install(pfm7(), current: await pc.detector.find(pfm7()));
      expect(r.blocked, isTrue);
      expect(pc.runs, isEmpty);
    });
  });

  group('a program with an installer (Slope Calculator)', () {
    setUp(() {
      pc.served[slopeUrl] = slopeSetup;
      // the fake installer: what the real one does to the registry
      pc.onRun = (exe, args) {
        if (p.basename(exe) == 'SlopeCalculator-Setup.exe') pc.installSlope('1.0.3');
        if (p.basename(exe) == 'Uninstall.exe') pc.registry.remove(FakePc.slopeKey);
        return 0;
      };
    });

    test('updates with the official installer, silently, from the downloads folder', () async {
      pc.installSlope('1.0.2');
      final r = await pc.installer().install(slope(), current: await pc.detector.find(slope()));
      expect(r.ok, isTrue, reason: r.message);
      expect(r.message, 'Slope Calculator is updated to 1.0.3.');
      expect(pc.runs.single.skip(1), ['/S']);
      expect(p.dirname(pc.runs.single.first), pc.places.downloads);
      expect(File(pc.runs.single.first).existsSync(), isFalse, reason: 'the installer is deleted afterwards');
    });

    test('open: never run its installer (it would close the program by force)', () async {
      pc.installSlope('1.0.2');
      pc.running.add('SlopeCalculator.exe');
      final r = await pc.installer().install(slope(), current: await pc.detector.find(slope()));
      expect(r.blocked, isTrue);
      expect(r.message, 'Close Slope Calculator first, then press Update again.');
      expect(pc.runs, isEmpty);
    });

    test('an installer that fails', () async {
      pc.onRun = (_, _) => 2;
      final r = await pc.installer().install(slope());
      expect(r.ok, isFalse);
      expect(r.message, contains('stopped (code 2)'));
    });

    test('Windows blocks the installer (Smart App Control): said plainly, marked as Windows', () async {
      pc.onRun = (exe, args) =>
          throw ProcessException(exe, args, 'An Application Control policy has blocked this file.', 4551);
      final r = await pc.installer().install(slope());
      expect(r.ok, isFalse);
      expect(r.byWindows, isTrue);
      expect(r.message, startsWith('Windows blocked the Slope Calculator installer.'));
      expect(r.message, contains('Smart App Control'));
      expect(r.message, contains('Keep Windows protection on.'));
      expect(r.message, contains('Contact SurveyX Support'));
      expect(r.message, contains('IT team on a managed PC'));
      expect(r.message, contains('web app where available'));
      expect(r.message, isNot(contains('settings → Off')));
      expect(r.message, isNot(contains('code-signed')));
      expect(r.message, isNot(contains('ProcessException')));
    });

    test('which errors are Windows blocking a program', () {
      expect(
        blockedByWindows(
          const ProcessException('a.exe', [], 'An Application Control policy has blocked this file.', 0),
        ),
        isTrue,
      );
      expect(blockedByWindows(const ProcessException('a.exe', [], 'x', 4551)), isTrue);
      expect(
        blockedByWindows(const ProcessException('a.exe', [], 'This program is blocked by group policy.', 1260)),
        isTrue,
      );
      expect(
        blockedByWindows(const ProcessException('a.exe', [], 'The system cannot find the file specified.', 2)),
        isFalse,
      );
      expect(blockedByWindows(Exception('Application Control policy')), isFalse);
    });

    test('installed, but not the version expected', () async {
      pc.onRun = (exe, args) {
        pc.installSlope('1.0.1');
        return 0;
      };
      final r = await pc.installer().install(slope());
      expect(r.ok, isFalse);
      expect(r.message, 'Slope Calculator was installed, but the version found is 1.0.1, not 1.0.3.');
    });

    test('a wrong SHA-256: the installer never runs', () async {
      final r = await pc.installer().install(slope(sha: 'b' * 64));
      expect(r.ok, isFalse);
      expect(pc.runs, isEmpty);
    });

    test('no download in the feed: nothing is tried', () async {
      final t = FeedTool(
        id: 'slope',
        name: 'Slope Calculator',
        platform: '',
        page: '',
        version: '1.0.3',
        install: builtInTools[4].install,
      );
      final r = await pc.installer().install(t);
      expect(r.ok, isFalse);
      expect(r.message, contains('can\'t be checked'));
    });

    test('uninstall runs its own uninstaller and waits until Windows no longer lists it', () async {
      pc.installSlope('1.0.3');
      final r = await pc.installer().uninstall(slope(), await pc.detector.find(slope()));
      expect(r.ok, isTrue, reason: r.message);
      expect(p.basename(pc.runs.single.first), 'Uninstall.exe');
      expect(pc.runs.single.skip(1), ['/S']);
    });

    test('an uninstaller that leaves it listed', () async {
      pc.installSlope('1.0.3');
      pc.onRun = (_, _) => 0;
      final r = await pc.installer().uninstall(slope(), await pc.detector.find(slope()));
      expect(r.ok, isFalse);
      expect(r.message, contains('still listed'));
    });

    test('every step goes into the log', () async {
      pc.installSlope('1.0.2');
      await pc.installer().install(slope(), current: await pc.detector.find(slope()));
      final log = File(pc.places.log).readAsStringSync();
      expect(log, contains('update slope 1.0.2 -> 1.0.3'));
      expect(log, contains('sha256 ${shaOf(slopeSetup)}'));
      expect(log, contains('done: 1.0.3'));
    });
  });

  group('command line for the Windows test', () {
    test('--install with a feed file writes the result', () async {
      final zip = roadproZip('3.5');
      pc.served[roadproUrl] = zip;
      final feed = File(p.join(pc.root.path, 'feed.json'))
        ..writeAsStringSync(
          jsonEncode({
            'schema': 1,
            'tools': [
              {
                'id': 'roadpro',
                'name': 'RoadPro',
                'platform': 'AutoCAD plugin',
                'page': 'https://www.surveyxdigital.com/roadpro',
                'version': '3.5',
                'download': {'url': roadproUrl, 'file': 'RoadPro.zip', 'size': zip.length, 'sha256': shaOf(zip)},
                'install': {
                  'kind': 'autocad-bundle',
                  'files': ['RoadPro.lsp', 'RP_PAVER.pat', 'README.txt'],
                  'main': 'RoadPro.lsp',
                },
              },
            ],
          }),
        );
      final out = p.join(pc.root.path, 'out.json');
      final args = ['--install=roadpro', '--feed=${feed.path}', '--result=$out'];
      expect(isCommandLine(args), isTrue);
      final code = await runCommandLine(args, places: pc.places, detector: pc.detector, installer: pc.installer());
      expect(code, 0);
      expect(jsonDecode(File(out).readAsStringSync()), {
        'ok': true,
        'blocked': false,
        'message': 'RoadPro 3.5 is installed.',
        'version': '3.5',
      });
    });

    test('a missing feed or tool is an error, not a crash', () async {
      final out = p.join(pc.root.path, 'out.json');
      expect(await runCommandLine(['--install=roadpro', '--result=$out'], places: pc.places, detector: pc.detector), 1);
      expect(
        await runCommandLine(
          ['--install=nope', '--feed=${p.join(pc.root.path, 'missing.json')}', '--result=$out'],
          places: pc.places,
          detector: pc.detector,
        ),
        1,
      );
      expect(jsonDecode(File(out).readAsStringSync())['ok'], isFalse);
    });
  });
}
