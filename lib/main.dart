import 'dart:io';

import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:path/path.dart' as p;
import 'package:webview_windows/webview_windows.dart';

import 'src/account/account.dart';
import 'src/account/api.dart';
import 'src/app.dart';
import 'src/brand.dart';
import 'src/cli.dart';
import 'src/roadpro/roadpro_pc.dart';
import 'src/state/store.dart';
import 'src/support/crash_log.dart';
import 'src/toolkit/detect.dart';
import 'src/toolkit/installer.dart';
import 'src/toolkit/toolkit_model.dart';
import 'src/ui/settings.dart';
import 'src/update/background.dart';
import 'src/workspace/app_view_mac.dart';
import 'src/workspace/workspace_shell.dart';

Future<void> main(List<String> args) async {
  // the Windows test: find, install or remove a tool, write the result and close
  if (isCommandLine(args)) exit(await runCommandLine(args));

  WidgetsFlutterBinding.ensureInitialized();
  if (Platform.isMacOS) return runMac();
  final places = Places.windows();
  // errors go into the same toolkit.log as the installs, for support
  CrashLog.start(appName: appName, version: appVersion, logPath: places.log);
  // the web apps' own browser data (their sign-in, offline copies) in the Toolkit's folder;
  // the Toolkit's uninstaller removes it
  try {
    await WebviewController.initializeEnvironment(userDataPath: p.join(places.toolkit, 'WebView'));
  } catch (_) {
    // no WebView2 on this PC: the workspace says so when an app is opened
  }
  // the Windows test: one web app inside the Toolkit's window, for a screenshot
  final preview = argValue(args, 'preview');
  if (preview != null) return runApp(WorkspacePreview(appId: preview));
  // the Windows tests (scrolling): a page on this PC (http://localhost only) in the same window
  final previewUrl = argValue(args, 'preview-url');
  final testPage = previewUrl == null ? null : Uri.tryParse(previewUrl);
  if (testPage != null && testPage.scheme == 'http' && (testPage.host == 'localhost' || testPage.host == '127.0.0.1')) {
    return runApp(WorkspacePreview(appId: 'excel-to-kml', url: testPage.toString()));
  }
  final store = await Store.open();
  final account = Account(Api(base: apiBase, client: http.Client()), store);
  final detector = WindowsDetector(places: places, folderManagerFolder: () => store.read(ToolkitModel.folderKey));
  final model = ToolkitModel(
    account: account,
    store: store,
    detector: detector,
    installer: ToolInstaller(places: places, detector: detector),
  );
  // the tray icon; started by Windows at sign-in (--tray) the window stays hidden until opened
  final tray = WindowsTray();
  await tray.start();
  runApp(
    ToolkitApp(
      account: account,
      model: model,
      settings: AppSettings(store),
      background: Background(tray: tray, startup: WindowsStartup()),
    ),
  );
}

/// The Toolkit on a Mac: the web apps (in Safari's engine), Auto Drafting, Project Folder Manager,
/// the account, trials and help, and the tools that have a Mac version (Terrain & Sections), which
/// it installs, updates and opens. The other tools' Windows programs aren't; Home points to their
/// web apps and pages. No tray, no start at sign-in, no self-update yet.
Future<void> runMac() async {
  final places = Places.mac();
  try {
    Directory(places.toolkit).createSync(recursive: true);
  } catch (_) {
    // the log just isn't written
  }
  CrashLog.start(appName: appName, version: appVersion, logPath: places.log);
  final store = await Store.open();
  final account = Account(Api(base: apiBase, client: http.Client(), platform: 'macos'), store);
  // the tools with a Mac version are installed into ~/Applications and opened from the Toolkit
  final detector = MacAppsDetector(places);
  final model = ToolkitModel(
    account: account,
    store: store,
    detector: detector,
    installer: ToolInstaller(places: places, detector: detector, isRunning: macIsRunning),
    start: macStart,
    isRunning: macIsRunning,
    windowsPrograms: false,
  );
  runApp(
    ToolkitApp(
      account: account,
      model: model,
      settings: AppSettings(store),
      views: macWebViewFactory,
      roadproPc: const NoAutocadPc(),
      checkUpdates: false,
    ),
  );
}
