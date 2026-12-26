// The tool list from the website's /api/toolkit/feed (the website's lib/toolkit/feed.ts): for each
// tool its latest version, the download with its SHA-256, and how it is found on a PC.
//
// The six tools are also built in ([builtInTools]), with how to find each one but no version, so
// the Toolkit can show what is installed before it has ever reached the website, and so the
// Windows test can check finding them without the website.
import '../site_hosts.dart';
import 'version.dart';

/// Links (pages, web apps, release notes) open only on these, over HTTPS
const allowedDownloadHosts = {...siteHosts, 'github.com'};

bool isAllowedUrl(String url) {
  final u = Uri.tryParse(url);
  return u != null && u.scheme == 'https' && allowedDownloadHosts.contains(u.host);
}

/// Downloads (what gets installed) only from the website and the owner's GitHub releases
bool isAllowedDownload(String url) {
  final u = Uri.tryParse(url);
  if (u == null || u.scheme != 'https') return false;
  if (siteHosts.contains(u.host)) return true;
  return u.host == 'github.com' && u.path.startsWith('/Asjad-Mehmood/') && u.path.contains('/releases/download/');
}

class FeedDownload {
  const FeedDownload({required this.url, required this.file, required this.size, required this.sha256});
  final String url;
  final String file;
  final int? size;
  final String sha256;

  static FeedDownload? from(Object? j) {
    if (j is! Map<String, Object?>) return null;
    final url = j['url'], file = j['file'], sha = j['sha256'], size = j['size'];
    if (url is! String || file is! String || sha is! String) return null;
    if (!isAllowedDownload(url) || !RegExp(r'^[0-9a-f]{64}$').hasMatch(sha)) return null;
    return FeedDownload(url: url, file: file, size: size is int ? size : null, sha256: sha);
  }
}

/// The Mac version of a Windows program, in the same release: a zip of its .app, installed into
/// ~/Applications by the Toolkit on a Mac (the website's FeedMac). Toolkits before 1.5 ignore it.
class FeedMac {
  const FeedMac({required this.version, required this.download, required this.app});
  final String version;
  final FeedDownload download;

  /// The app's folder in the zip and in Applications, for example "SurveyX Terrain & Sections.app"
  final String app;

  static final _appName = RegExp(r'^[A-Za-z0-9 _.&()-]{1,80}\.app$');

  static FeedMac? from(Object? j) {
    if (j is! Map<String, Object?>) return null;
    final version = j['version'], app = j['app'];
    final dl = FeedDownload.from(j);
    if (dl == null || version is! String || !looksLikeVersion(version)) return null;
    if (app is! String || !_appName.hasMatch(app) || app.contains('..')) return null;
    return FeedMac(version: version, download: dl, app: app);
  }
}

/// How a tool is found (and later installed) on a PC
class InstallInfo {
  const InstallInfo({
    required this.kind,
    this.registryKey,
    this.exe = const [],
    this.opensAfterSilentInstall = false,
    this.quietArgs = const [],
    this.files = const [],
    this.keep = const [],
    this.main,
    this.needs,
  });

  /// installer (NSIS, in the registry), autocad-bundle (RoadPro) or zip (Project Folder Manager);
  /// on a Mac, mac-app: a tool's Mac version ([FeedTool.forMac]), never read from the feed
  final String kind;
  final String? registryKey;
  final List<String> exe;

  /// The installer opens the program after a silent install, so it can't update in the background.
  /// False when the feed gives [quietArgs]: then it installs without opening it.
  final bool opensAfterSilentInstall;

  /// Switches for an install that doesn't open the program (Excel to KML from 4.4.3 and Traverse &
  /// Level from 2.1.1: /S /NOLAUNCH). Empty: plain /S. Toolkits before 0.6.3 don't read this.
  final List<String> quietArgs;
  final List<String> files;
  final List<String> keep;
  final String? main;
  final String? needs;

  static List<String> _strings(Object? v) => [if (v is List) ...v.whereType<String>()];

  static InstallInfo? from(Object? j) {
    if (j is! Map<String, Object?>) return null;
    final kind = j['kind'];
    if (kind is! String || !const {'installer', 'autocad-bundle', 'zip'}.contains(kind)) return null;
    final key = j['registryKey'];
    if (kind == 'installer' && (key is! String || !RegExp(r'^[A-Za-z0-9_.-]{1,64}$').hasMatch(key))) return null;
    bool plainName(String s) => RegExp(r'^[A-Za-z0-9 _.&()-]{1,80}$').hasMatch(s) && !s.contains('..');
    // only plain switches such as /NOLAUNCH, and always with /S, or not at all
    final quiet = _strings(j['quietArgs']);
    final quietArgs =
        kind == 'installer' &&
            quiet.length <= 4 &&
            quiet.contains('/S') &&
            quiet.every(RegExp(r'^/[A-Z]{1,16}$').hasMatch)
        ? quiet
        : const <String>[];
    return InstallInfo(
      kind: kind,
      registryKey: key is String ? key : null,
      exe: _strings(j['exe']).where(plainName).toList(),
      opensAfterSilentInstall: j['opensAfterSilentInstall'] == true && quietArgs.isEmpty,
      quietArgs: quietArgs,
      files: _strings(j['files']).where(plainName).toList(),
      keep: _strings(j['keep']).where(plainName).toList(),
      main: j['main'] is String && plainName(j['main']! as String) ? j['main']! as String : null,
      needs: j['needs'] is String ? j['needs']! as String : null,
    );
  }
}

class FeedTool {
  const FeedTool({
    required this.id,
    required this.name,
    required this.platform,
    required this.page,
    required this.install,
    this.webApp,
    this.version,
    this.released,
    this.notes,
    this.download,
    this.problems = const [],
    this.trialMinutes,
    this.mac,
  });

  final String id;
  final String name;
  final String platform;
  final String page;
  final String? webApp;

  /// null when the website couldn't read it just now
  final String? version;
  final String? released;
  final String? notes;
  final FeedDownload? download;
  final InstallInfo install;
  final List<String> problems;

  /// The minutes each account may use it before asking for access (Admin → Survey Toolkit → Apps);
  /// null: free to use. Toolkits before 0.9 don't read it.
  final int? trialMinutes;

  /// The Mac version, when the program has one
  final FeedMac? mac;

  /// On a Mac: this tool as its Mac version, installed and updated like a program (kind mac-app,
  /// the .app's name in [InstallInfo.main]); null when it has none
  FeedTool? forMac() {
    final m = mac;
    if (m == null) return null;
    return FeedTool(
      id: id,
      name: name,
      platform: 'Mac',
      page: page,
      webApp: webApp,
      version: m.version,
      released: released,
      notes: notes,
      download: m.download,
      install: InstallInfo(kind: 'mac-app', main: m.app),
      problems: problems,
      trialMinutes: trialMinutes,
      mac: m,
    );
  }

  static int? _trial(Object? v) {
    if (v is! Map) return null;
    final m = v['minutes'];
    return m is int && m >= 1 && m <= 43200 ? m : null;
  }

  static FeedTool? from(Object? j) {
    if (j is! Map<String, Object?>) return null;
    final id = j['id'], name = j['name'], platform = j['platform'], page = j['page'];
    final install = InstallInfo.from(j['install']);
    if (id is! String || name is! String || platform is! String || page is! String || install == null) return null;
    if (!isAllowedUrl(page)) return null;
    final version = j['version'];
    final webApp = j['webApp'], notes = j['notes'];
    return FeedTool(
      id: id,
      name: name,
      platform: platform,
      page: page,
      webApp: webApp is String && isAllowedUrl(webApp) ? webApp : null,
      version: version is String && looksLikeVersion(version) ? version : null,
      released: j['released'] is String ? j['released']! as String : null,
      notes: notes is String && isAllowedUrl(notes) ? notes : null,
      download: FeedDownload.from(j['download']),
      install: install,
      problems: [if (j['problems'] is List) ...(j['problems']! as List).whereType<String>()],
      trialMinutes: _trial(j['trial']),
      mac: FeedMac.from(j['mac']),
    );
  }
}

class Feed {
  const Feed({required this.tools, this.generated});
  final List<FeedTool> tools;
  final DateTime? generated;

  /// Feed format this Toolkit reads
  static const schema = 1;

  /// null when it isn't a feed this Toolkit can read
  static Feed? from(Object? j) {
    if (j is! Map<String, Object?> || j['schema'] != schema) return null;
    final list = j['tools'];
    if (list is! List) return null;
    final tools = list.map(FeedTool.from).whereType<FeedTool>().toList();
    if (tools.isEmpty) return null;
    return Feed(tools: tools, generated: DateTime.tryParse((j['generated'] as String?) ?? ''));
  }
}

/// Project Folder Manager 6.2 and earlier: a zip the Toolkit unzipped into its own folder. Version 7
/// installs like any other program; a 6.2 copy is still found, offered the update and tidied up
/// afterwards (detect.dart, installer.dart).
const folderManagerZip = InstallInfo(
  kind: 'zip',
  files: ['Project_Folder_Manager.exe', 'Project_Folder_Manager.hta', 'READ_ME.txt', 'dashboard_icon.ico'],
  keep: ['Project_Folder_Manager_config.txt'],
  main: 'Project_Folder_Manager.exe',
);

/// The tools as T0 found them (the Toolkit's docs/TOOLS.md) and Auto Draft: how to find each one, no versions
const builtInTools = [
  FeedTool(
    id: 'excel-to-kml',
    name: 'Excel to KML',
    platform: 'Windows',
    page: 'https://www.surveyxdigital.com/download',
    install: InstallInfo(
      kind: 'installer',
      registryKey: 'ExcelToKMLPro',
      exe: ['ExcelToKML.exe', 'ExcelToKMLPro.exe'],
      opensAfterSilentInstall: true,
    ),
  ),
  FeedTool(
    id: 'roadpro',
    name: 'RoadPro',
    platform: 'AutoCAD plugin',
    page: 'https://www.surveyxdigital.com/roadpro',
    install: InstallInfo(
      kind: 'autocad-bundle',
      files: ['RoadPro.lsp', 'RP_PAVER.pat', 'README.txt'],
      main: 'RoadPro.lsp',
      needs: 'Full AutoCAD, Civil 3D or Map 3D 2014 or newer (not AutoCAD LT)',
    ),
  ),
  FeedTool(
    id: 'traverse',
    name: 'Traverse & Level',
    platform: 'Web app and Windows',
    page: 'https://www.surveyxdigital.com/traverse',
    webApp: 'https://www.surveyxdigital.com/traverse/app',
    install: InstallInfo(
      kind: 'installer',
      registryKey: 'TraversePro',
      exe: ['TraverseLevel.exe', 'TraversePro.exe'],
      opensAfterSilentInstall: true,
    ),
  ),
  // version 7 and later: a Windows program with an installer (github.com/Asjad-Mehmood/Project-manager)
  FeedTool(
    id: 'folder-manager',
    name: 'Project Folder Manager',
    platform: 'Windows',
    page: 'https://www.surveyxdigital.com/project-folder-manager',
    install: InstallInfo(kind: 'installer', registryKey: 'ProjectFolderManager', exe: ['ProjectFolderManager.exe']),
  ),
  FeedTool(
    id: 'slope',
    name: 'Slope Calculator',
    platform: 'Web app and Windows',
    page: 'https://www.surveyxdigital.com/slope-calculation',
    webApp: 'https://www.surveyxdigital.com/slope-calculation/app',
    install: InstallInfo(kind: 'installer', registryKey: 'SlopeCalculator', exe: ['SlopeCalculator.exe']),
  ),
  // github.com/Asjad-Mehmood/auto-draft-app; a silent install (/S) doesn't open it
  FeedTool(
    id: 'auto-draft',
    name: 'Auto Draft',
    platform: 'Windows',
    page: 'https://www.surveyxdigital.com/auto-draft',
    install: InstallInfo(kind: 'installer', registryKey: 'AutoDraft', exe: ['AutoDraft.exe']),
  ),
];
