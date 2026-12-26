// The Tools page's state: the feed from the website, what is installed on this PC, each tool's
// status, and the install, update or uninstall in progress (one at a time, lib/src/toolkit/
// installer.dart).
//
// After each check the Toolkit tells the website (testers only, /api/toolkit/event) this PC's
// name, Windows version and installed versions, and after each job what it did, for
// Admin → Toolkit (beta).
import 'dart:async';
import 'dart:io';
import 'dart:math' as math;

import 'package:flutter/foundation.dart';

import '../account/account.dart';
import '../account/api.dart';
import '../brand.dart';
import '../state/store.dart';
import '../update/update_prefs.dart';
import 'detect.dart';
import 'feed.dart';
import 'installer.dart';
import 'status.dart';
import 'trial.dart';

/// Starts a program on its own, in [folder], with [args]
typedef ProgramStarter = Future<void> Function(String program, List<String> args, String folder);

/// The programs with a sign-in of their own: opened from the Toolkit, they are given a one-use code
/// for the Toolkit's account (`--signin-code=`), so the user signs in once
const signsInFromToolkit = {'excel-to-kml', 'traverse', 'slope', 'auto-draft'};

class ToolkitModel extends ChangeNotifier {
  ToolkitModel({
    required this.account,
    required this.store,
    required this.detector,
    this.installer,
    ProgramStarter? start,
    IsRunning? isRunning,
    this.trialTick = const Duration(minutes: 1),
    this.windowsPrograms = true,
  }) : _start = start ?? _startDetached,
       _isRunning = isRunning ?? windowsIsRunning {
    final kept = Feed.from(store.readJson(_feedKey));
    if (kept != null) {
      _feed = kept;
      fromKept = true;
    }
    for (final e in (store.readJson(_trialsKey)?['apps'] as List?) ?? const []) {
      if (TrialState.from(e) case final t?) _trials[t.app] = t;
    }
    final at = store.read(_checkedKey);
    checkedAt = at == null ? null : DateTime.tryParse(at);
    // the cards say when an update happens by itself
    updates.addListener(notifyListeners);
  }

  final Account account;
  final Store store;
  final Detector detector;

  /// null: install and uninstall aren't offered (look only)
  final ToolInstaller? installer;

  /// The tools' Windows programs can be used on this computer: false on a Mac, where the Toolkit
  /// shows the web apps, Auto Drafting and Project Folder Manager, installs the tools that have a
  /// Mac version ([FeedTool.forMac]) and points to the rest
  final bool windowsPrograms;

  static const _feedKey = 'feed';
  static const _checkedKey = 'checked';
  static const _deviceKey = 'device';
  static const _windowsBlockedKey = 'windows-blocked';
  static const _trialsKey = 'trials';

  /// Where the folder of a Project Folder Manager the user unzipped themselves is kept
  static const folderKey = 'folder-manager-folder';

  Api get api => account.api;

  /// Each tool's Automatic or Ask me (T5)
  late final UpdatePrefs updates = UpdatePrefs(store);

  Feed? _feed;

  /// The tools: from the website's feed, or the built-in list before it has been reached
  /// On a Mac a tool with a Mac version is that version (installed, updated and opened like a program)
  List<FeedTool> get tools {
    final all = _feed?.tools ?? builtInTools;
    return windowsPrograms ? all : [for (final t in all) t.forMac() ?? t];
  }

  /// The feed shown was kept from an earlier check (no connection now)
  bool fromKept = false;

  /// The website hasn't been reached yet, so there are no latest versions
  bool get noFeed => _feed == null;

  DateTime? checkedAt;
  bool busy = false;
  String? problem;

  final Map<String, Installed> _installed = {};
  bool _autocad = true;

  Installed? installedOf(String id) => _installed[id];
  bool get hasAutocad => _autocad;

  ToolState stateOfTool(FeedTool t) => stateOf(t, _installed[t.id], autocad: _autocad);

  int countIn(ToolState s) => tools.where((t) => stateOfTool(t) == s).length;

  /// The folder of a Project Folder Manager the user unzipped themselves
  String? get folderManagerFolder => store.read(folderKey);

  /// This PC's id for the website: made once, kept
  String get deviceId {
    final kept = store.read(_deviceKey);
    if (kept != null && RegExp(r'^[A-Za-z0-9-]{8,64}$').hasMatch(kept)) return kept;
    final r = math.Random.secure();
    final id = 'pc-${List.generate(24, (_) => '0123456789abcdef'[r.nextInt(16)]).join()}';
    store.write(_deviceKey, id);
    return id;
  }

  /// Reads the feed and looks on this PC again
  Future<void> refresh() async {
    if (busy) return;
    busy = true;
    problem = null;
    notifyListeners();
    try {
      try {
        final j = await api.call('GET', '/api/toolkit/feed');
        final feed = Feed.from(j);
        if (feed == null) {
          problem = 'The tool list from surveyxdigital.com could not be read. This Toolkit may need an update.';
        } else {
          _feed = feed;
          fromKept = false;
          store.writeJson(_feedKey, j);
          checkedAt = DateTime.now();
          store.write(_checkedKey, checkedAt!.toIso8601String());
        }
      } on ApiError catch (e) {
        problem = e.status == null
            ? 'No connection to surveyxdigital.com. Showing what was known at the last check.'
            : e.message;
        if (_feed != null) fromKept = true;
      }
      await loadTrials();
      await detect();
      unawaited(report());
    } finally {
      busy = false;
      notifyListeners();
    }
  }

  /// Looks on this PC for each tool
  Future<void> detect() async {
    _autocad = await detector.hasAutocad();
    for (final t in tools) {
      try {
        _installed[t.id] = await detector.find(t);
      } catch (_) {
        _installed[t.id] = Installed.none;
      }
    }
    notifyListeners();
  }

  /// What this PC has, for Admin → Toolkit (beta). Problems are ignored: it is sent again next time.
  Future<void> report({List<Map<String, Object?>> events = const []}) async {
    // a Mac has none of the tools' programs: nothing to report
    if (account.beta != BetaAccess.tester || !windowsPrograms) return;
    try {
      await api.call('POST', '/api/toolkit/event', {
        'device': {
          'id': deviceId,
          'name': _safe(() => Platform.localHostname),
          'windows': _safe(() => Platform.operatingSystemVersion),
          'toolkitVersion': appVersion,
          'tools': {for (final t in tools) t.id: _installed[t.id]?.version ?? ''},
        },
        'events': events,
      });
    } on ApiError {
      // offline or refused: the next check sends it again
    }
  }

  static String _safe(String Function() read) {
    try {
      return read();
    } catch (_) {
      return '';
    }
  }

  /// tool id → the version whose installer Windows blocked on this PC (kept across restarts).
  /// Nothing tries that version again by itself; pressing Install or Update does, once.
  Map<String, String> get windowsBlocked => {
    for (final e in (store.readJson(_windowsBlockedKey) ?? const <String, Object?>{}).entries)
      if (e.value is String) e.key: e.value! as String,
  };

  bool _blockedNow(FeedTool t) => t.version != null && windowsBlocked[t.id] == t.version;

  void _noteWindowsBlocked(FeedTool t, JobResult r) {
    final m = windowsBlocked;
    if (r.byWindows && t.version != null) {
      m[t.id] = t.version!;
    } else if (r.ok) {
      m.remove(t.id);
    } else {
      return;
    }
    store.writeJson(_windowsBlockedKey, m);
  }

  /// Opening it from the Toolkit updates it first (Automatic, and its installer opens it anyway)
  bool updatesOnOpen(FeedTool t) =>
      installer != null && !jobRunning && !_blockedNow(t) && updatesWhenOpened(t, stateOfTool(t), updates.modeOf(t.id));

  // ------------------------------------------------------------------ trials

  final IsRunning _isRunning;

  /// How often use of an open trial app is counted (a minute; shorter in tests)
  final Duration trialTick;

  final Map<String, TrialState> _trials = {};
  final Map<String, Timer> _watching = {};

  /// This account's trial of [t]; null for an app without a trial or before the website answered
  TrialState? trialOf(FeedTool t) => t.trialMinutes == null ? null : _trials[t.id];

  /// The Toolkit doesn't open [t]: its trial is used up or SurveyX closed it (or nobody is signed in)
  bool trialBlocks(FeedTool t) => t.trialMinutes != null && (!account.signedIn || (trialOf(t)?.blocks ?? false));

  /// Is the use of [t] being counted now?
  bool counting(FeedTool t) => _watching.containsKey(t.id);

  /// Reads this account's trials from the website; offline, the last known ones stay
  Future<void> loadTrials() async {
    if (!account.signedIn || !tools.any((t) => t.trialMinutes != null)) return;
    try {
      final j = await api.call('GET', '/api/toolkit/access');
      _trials.clear();
      for (final e in (j['apps'] as List?) ?? const []) {
        if (TrialState.from(e) case final t?) _trials[t.app] = t;
      }
      _keepTrials();
    } on ApiError {
      // offline or refused: the last known ones
    }
    notifyListeners();
  }

  void _keepTrials() => store.writeJson(_trialsKey, {
    'apps': [for (final t in _trials.values) t.toJson()],
  });

  void _setTrial(Map<String, Object?> j) {
    final t = TrialState.from(j);
    if (t == null) return;
    _trials[t.app] = t;
    _keepTrials();
    notifyListeners();
  }

  /// Counts [t]'s use about once a [trialTick] while its program is open
  void _watch(FeedTool t) {
    final exe = _installed[t.id]?.program;
    if (_disposed || exe == null || _watching.containsKey(t.id)) return;
    final name = exe.split(RegExp(r'[\\/]')).last;
    _watching[t.id] = Timer.periodic(trialTick, (_) => unawaited(_tick(t, name)));
    notifyListeners();
  }

  void _stopWatching(String id) {
    _watching.remove(id)?.cancel();
    notifyListeners();
  }

  bool _ticking = false;

  Future<void> _tick(FeedTool t, String exeName) async {
    if (_ticking) return;
    _ticking = true;
    try {
      if (!await _isRunning(exeName)) return _stopWatching(t.id);
      // the website counts at most two minutes a report
      final seconds = trialTick.inSeconds.clamp(1, 120);
      final j = await api.call('POST', '/api/toolkit/access', {'action': 'use', 'app': t.id, 'seconds': seconds});
      _setTrial(j);
      // used up: the copy that is open stays open; the Toolkit won't open it again
      if (trialOf(t)?.stage != TrialStage.trial) _stopWatching(t.id);
    } on ApiError catch (e) {
      // offline: that minute isn't counted. No trial any more, or signed out: stop counting.
      if (e.status != null) _stopWatching(t.id);
    } finally {
      _ticking = false;
    }
  }

  /// Asks SurveyX for access to [t]; null when sent, else why not
  Future<String?> askForAccess(FeedTool t, String message) async {
    try {
      _setTrial(
        await api.call('POST', '/api/toolkit/access', {'action': 'request', 'app': t.id, 'message': message.trim()}),
      );
      return null;
    } on ApiError catch (e) {
      if (e.status == 409) await loadTrials();
      return e.message;
    }
  }

  bool _disposed = false;

  /// A check or a count that ends after the model is gone says nothing
  @override
  void notifyListeners() {
    if (!_disposed) super.notifyListeners();
  }

  @override
  void dispose() {
    _disposed = true;
    for (final w in _watching.values) {
      w.cancel();
    }
    _watching.clear();
    super.dispose();
  }

  /// Opens an installed program; one that [updatesOnOpen] is updated first, and its installer
  /// opens the new version. An app whose trial is used up isn't opened ([trialBlocks]).
  Future<bool> open(FeedTool t) async {
    if (trialBlocks(t)) return false;
    if (updatesOnOpen(t)) {
      final r = await install(t, automatic: true);
      if (r.ok) return true;
      // open, or the update failed: the version that is there opens
    }
    final program = _installed[t.id]?.program;
    if (program == null || !File(program).existsSync()) return false;
    // the programs that have a sign-in open signed in to the Toolkit's account
    final code = signsInFromToolkit.contains(t.id) ? await account.appCode(t.id) : null;
    try {
      await _start(program, [if (code != null) '--signin-code=$code'], File(program).parent.path);
    } catch (_) {
      return false;
    }
    unawaited(
      report(
        events: [
          {'tool': t.id, 'action': 'opened', 'to': _installed[t.id]?.version ?? ''},
        ],
      ),
    );
    if (t.trialMinutes != null) _watch(t);
    return true;
  }

  final ProgramStarter _start;

  static Future<void> _startDetached(String program, List<String> args, String folder) =>
      Process.start(program, args, mode: ProcessStartMode.detached, workingDirectory: folder);

  /// The user points at the Project Folder Manager they unzipped themselves
  Future<void> setFolderManagerFolder(String folder) async {
    store.write(folderKey, folder);
    for (final t in tools.where((t) => t.install.kind == 'zip')) {
      _installed[t.id] = await detector.find(t);
    }
    notifyListeners();
    unawaited(report());
  }

  // ------------------------------------------------------------------ recent activity

  static const _activityKey = 'activity';

  /// What the Toolkit did on this PC, newest first (installs, updates, removals), for Home's
  /// Recent activity. Kept on this PC, the last 30.
  List<ActivityEntry> get activity => [
    for (final e in (store.readJson(_activityKey)?['items'] as List?) ?? const []) ?ActivityEntry.from(e),
  ];

  void _log(FeedTool t, String action, String? version) {
    final items = [
      ActivityEntry(toolId: t.id, name: t.name, action: action, version: version, at: DateTime.now()).toJson(),
      for (final a in activity.take(29)) a.toJson(),
    ];
    store.writeJson(_activityKey, {'items': items});
  }

  // ------------------------------------------------------------------ install, update, uninstall

  /// The tool with a job running, and how far it is
  String? jobTool;
  JobProgress? jobProgress;

  /// The last job's result on each tool's card, until the next one
  final Map<String, JobResult> results = {};

  bool get jobRunning => jobTool != null;

  /// Can the Toolkit install or update this tool now?
  /// On a Mac only a tool's Mac version is installed.
  bool canInstall(FeedTool t) =>
      installer != null &&
      (windowsPrograms || t.install.kind == 'mac-app') &&
      t.download != null &&
      t.version != null &&
      !jobRunning;

  /// Why the Toolkit can't uninstall this tool, or null when it can
  String? cannotUninstall(FeedTool t) {
    final i = _installed[t.id];
    if (installer == null || i == null) return 'Not available';
    return installer!.cannotUninstall(t, i);
  }

  /// Installs or updates [t]; [automatic] when nobody pressed Update (T5)
  Future<JobResult> install(FeedTool t, {bool automatic = false}) async {
    // Windows blocked this version's installer before: only the user tries it again
    if (automatic && _blockedNow(t)) return JobResult.failed(windowsBlockedText(t.name), byWindows: true);
    final before = _installed[t.id];
    final from = before != null && before.found ? before.version : null;
    final r = await _job(
      t,
      (inst) => inst.install(t, current: before != null && before.found ? before : null, onProgress: _progress),
      (r) => {
        'tool': t.id,
        'action': r.ok ? (from == null ? 'installed' : 'updated') : 'failed',
        'from': from ?? '',
        'to': r.version ?? t.version ?? '',
        if (!r.ok || automatic) 'message': [if (automatic) 'automatic', if (!r.ok) r.message].join(': '),
      },
      // an automatic update that found the tool open says nothing on the card: it tries again later
      showBlocked: !automatic,
    );
    _noteWindowsBlocked(t, r);
    return r;
  }

  Future<JobResult> uninstall(FeedTool t) async {
    final before = _installed[t.id] ?? Installed.none;
    return _job(
      t,
      (inst) => inst.uninstall(t, before),
      (r) => {
        'tool': t.id,
        'action': r.ok ? 'uninstalled' : 'failed',
        'from': before.version ?? '',
        if (!r.ok) 'message': 'uninstall: ${r.message}',
      },
    );
  }

  void _progress(JobProgress p) {
    jobProgress = p;
    notifyListeners();
  }

  Future<JobResult> _job(
    FeedTool t,
    Future<JobResult> Function(ToolInstaller) work,
    Map<String, Object?> Function(JobResult) event, {
    bool showBlocked = true,
  }) async {
    final inst = installer;
    if (inst == null) return const JobResult.failed('Installing isn\'t available in this Toolkit.');
    if (jobRunning) return const JobResult.blocked('Another tool is being installed. Wait for it to finish.');
    jobTool = t.id;
    jobProgress = null;
    results.remove(t.id);
    notifyListeners();
    JobResult r;
    try {
      r = await work(inst);
    } catch (e) {
      r = JobResult.failed('Something went wrong: $e');
    }
    try {
      _installed[t.id] = await detector.find(t);
    } catch (_) {
      // shown as before; the next check looks again
    }
    if (!r.blocked || showBlocked) results[t.id] = r;
    jobTool = null;
    jobProgress = null;
    notifyListeners();
    // a tool that was open: nothing happened, nothing to report
    if (!r.blocked) {
      final e = event(r);
      _log(t, e['action']! as String, (e['to'] as String?) ?? (e['from'] as String?));
      unawaited(report(events: [e]));
    }
    return r;
  }
}

/// One line of Recent activity: a tool, what happened (installed, updated, uninstalled, failed),
/// the version and when
@immutable
class ActivityEntry {
  const ActivityEntry({required this.toolId, required this.name, required this.action, required this.at, this.version});
  final String toolId;
  final String name;
  final String action;
  final String? version;
  final DateTime at;

  static ActivityEntry? from(Object? j) {
    if (j is! Map) return null;
    final at = DateTime.tryParse('${j['at']}');
    final id = j['tool'], name = j['name'], action = j['action'];
    if (at == null || id is! String || name is! String || action is! String) return null;
    final v = j['version'];
    return ActivityEntry(
      toolId: id,
      name: name,
      action: action,
      at: at,
      version: v is String && v.isNotEmpty ? v : null,
    );
  }

  Map<String, Object?> toJson() => {
    'tool': toolId,
    'name': name,
    'action': action,
    'at': at.toIso8601String(),
    if (version != null) 'version': version,
  };
}
