// One web app inside the Toolkit's window on a Mac: Safari's engine (WKWebView, through
// webview_flutter). The same rules as WebView2 on Windows (app_view.dart): the website and its
// sign-in stay inside, other web pages and email open in the browser, nothing else opens.
//
// WKWebView doesn't save downloads by itself, so a file a web app makes (Excel to KML's KML, a
// report) is handed to the Toolkit, which asks where to save it (saveScript below).
import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:file_selector/file_selector.dart' as fs;
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:webview_flutter/webview_flutter.dart';

import '../ui/widgets.dart';
import 'app_view.dart';
import 'apps.dart';

AppViewHandle macWebViewFactory(WorkspaceApp app, Future<String> Function() start) => MacWebViewHandle(app, start);

/// What the page sends to save a file: {name, data: a data: URL} or {name, error}
@visibleForTesting
({String name, Uint8List? bytes, String? error})? readSaveMessage(String message) {
  Object? j;
  try {
    j = jsonDecode(message);
  } on FormatException {
    return null;
  }
  if (j is! Map) return null;
  final name = safeFileName(j['name'] is String ? j['name'] as String : '');
  if (j['error'] is String) return (name: name, bytes: null, error: j['error'] as String);
  final data = j['data'];
  if (data is! String) return null;
  final comma = data.indexOf(',');
  if (!data.startsWith('data:') || comma < 0 || !data.substring(0, comma).endsWith(';base64')) return null;
  try {
    return (name: name, bytes: base64Decode(data.substring(comma + 1)), error: null);
  } on FormatException {
    return null;
  }
}

/// A file name the page suggests, without folders or odd characters
@visibleForTesting
String safeFileName(String name) {
  final base = name.split(RegExp(r'[\\/]')).last.replaceAll(RegExp(r'[\x00-\x1f:*?"<>|]'), '').trim();
  return base.isEmpty || base == '.' || base == '..' ? 'download' : base;
}

/// Hands files the page saves (links with `download`, blob: and data: links) to the Toolkit.
/// Pages often take the blob away right after the click, so that waits a minute.
const saveScript = r'''
(function () {
  if (window.__surveyToolkitSave) return;
  window.__surveyToolkitSave = true;
  var revoke = URL.revokeObjectURL.bind(URL);
  URL.revokeObjectURL = function (u) { setTimeout(function () { revoke(u); }, 60000); };
  function wanted(a) {
    var h = a && a.href || '';
    return !!h && (a.hasAttribute('download') || h.indexOf('blob:') === 0 || h.indexOf('data:') === 0);
  }
  function save(a) {
    var name = a.getAttribute('download') || 'download';
    fetch(a.href).then(function (r) { return r.blob(); }).then(function (b) {
      var fr = new FileReader();
      fr.onload = function () { SurveyToolkitSave.postMessage(JSON.stringify({ name: name, data: fr.result })); };
      fr.readAsDataURL(b);
    }).catch(function (e) { SurveyToolkitSave.postMessage(JSON.stringify({ name: name, error: String(e) })); });
  }
  var click = HTMLAnchorElement.prototype.click;
  HTMLAnchorElement.prototype.click = function () {
    if (wanted(this)) { save(this); return; }
    return click.apply(this, arguments);
  };
  document.addEventListener('click', function (e) {
    var a = e.target && e.target.closest ? e.target.closest('a') : null;
    if (!wanted(a)) return;
    e.preventDefault();
    e.stopPropagation();
    save(a);
  }, true);
})();
''';

class MacWebViewHandle implements AppViewHandle {
  MacWebViewHandle(this.app, this._start) {
    unawaited(_open());
  }

  final WorkspaceApp app;
  final Future<String> Function() _start;
  late final WebViewController _controller;
  final _state = ValueNotifier(const AppViewState());
  bool _ready = false;
  bool _disposed = false;

  @override
  ValueListenable<AppViewState> get state => _state;

  void _set(AppViewState s) {
    if (!_disposed) _state.value = s;
  }

  Future<void> _open() async {
    try {
      _controller = WebViewController();
      await _controller.setJavaScriptMode(JavaScriptMode.unrestricted);
      await _controller.addJavaScriptChannel(
        'SurveyToolkitSave',
        onMessageReceived: (m) => unawaited(_save(m.message)),
      );
      await _controller.setNavigationDelegate(
        NavigationDelegate(
          onNavigationRequest: _onNavigation,
          onPageStarted: (_) => _set(_state.value.copyWith(loading: true)),
          onPageFinished: (url) async {
            if (_disposed) return;
            try {
              await _controller.runJavaScript(saveScript);
              final back = await _controller.canGoBack();
              _set(_state.value.copyWith(loading: false, url: url, canGoBack: back));
            } catch (_) {
              _set(_state.value.copyWith(loading: false, url: url));
            }
          },
          onUrlChange: (c) => c.url == null ? null : _set(_state.value.copyWith(url: c.url)),
        ),
      );
      _ready = true;
      _set(_state.value.copyWith());
      await _controller.loadRequest(Uri.parse(await _start()));
    } catch (e) {
      _set(AppViewState(loading: false, problem: '${app.name} could not be shown here: $e'));
    }
  }

  /// The website stays inside; web pages and email go to the browser; anything else is refused
  NavigationDecision _onNavigation(NavigationRequest r) {
    final u = Uri.tryParse(r.url);
    if (u == null) return NavigationDecision.prevent;
    if (r.url == 'about:blank' || staysInside(u) || u.scheme == 'blob' || u.scheme == 'data') {
      return NavigationDecision.navigate;
    }
    if (opensInBrowser(u)) unawaited(launchUrl(u, mode: LaunchMode.externalApplication));
    return NavigationDecision.prevent;
  }

  Future<void> _save(String message) async {
    final m = readSaveMessage(message);
    if (m == null || m.bytes == null) return;
    final where = await fs.getSaveLocation(suggestedName: m.name, confirmButtonText: 'Save');
    if (where == null) return;
    try {
      await File(where.path).writeAsBytes(m.bytes!, flush: true);
    } catch (_) {
      // the folder can't be written: nothing saved; the user picks another
    }
  }

  @override
  Widget build(BuildContext context) => ValueListenableBuilder(
    valueListenable: _state,
    builder: (context, s, _) {
      if (s.problem != null) {
        return Center(
          child: Padding(
            padding: const EdgeInsets.all(24),
            child: Notice(s.problem!, kind: NoticeKind.warning),
          ),
        );
      }
      if (!_ready) return const Center(child: CircularProgressIndicator());
      return WebViewWidget(controller: _controller);
    },
  );

  @override
  Future<void> back() async {
    if (_ready && await _controller.canGoBack()) await _controller.goBack();
  }

  @override
  Future<void> reload() async => _ready ? _controller.reload() : null;

  @override
  Future<void> forget() async {
    await WebViewCookieManager().clearCookies();
    if (_ready) await _controller.clearLocalStorage();
  }

  @override
  void dispose() {
    _disposed = true;
    _state.dispose();
  }
}
