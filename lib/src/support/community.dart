// The SurveyX community, the same in every program from SurveyX Digital:
//  - Help → Community: questions on the program's topics, read from the website, with Join and
//    Browse buttons that open the browser
//  - after the second finished export in a session, one small note offering it (once a run)
// Nothing about the person is sent: the website only counts that the note was shown or pressed.
import 'dart:async';
import 'dart:convert';

import 'package:flutter/material.dart';
import 'package:http/http.dart' as http;
import 'package:shared_preferences/shared_preferences.dart';

import 'help.dart';

const _site = 'www.surveyxdigital.com';

/// The SurveyX colours every program shares
const _navy = Color(0xFF0B2A35);
const _gold = Color(0xFFFFD100);

/// The website's name for each program (lib/content/appCommunity.ts on the website)
const _apps = {
  'slope': 'slope',
  'folder-manager': 'project-folder-manager',
  'auto-draft': 'auto-draft',
  'toolkit': 'toolkit',
  'roadpro': 'roadpro',
};
String communityAppId(String program) => _apps[program] ?? program;

/// The website's join page for [program]: sign up or in, then the welcome steps (members go
/// straight to the community), marked with where the visit came from
String communityUrl(String program) =>
    Uri.https(_site, '/surveying-community/join', {'from': 'app-${communityAppId(program)}'}).toString();

class CommunityQuestion {
  const CommunityQuestion({required this.title, required this.url, required this.answers, required this.solved});
  final String title;
  final String url;
  final int answers;
  final bool solved;
}

class CommunityFeed {
  const CommunityFeed({
    required this.topicName,
    required this.questions,
    required this.join,
    required this.browse,
    required this.members,
    required this.questionCount,
  });
  final String topicName;
  final List<CommunityQuestion> questions;
  final String join;
  final String browse;
  final int members;
  final int questionCount;

  /// Only website addresses are opened
  static String? _url(Object? v) {
    if (v is! String) return null;
    final u = Uri.tryParse(v);
    return u != null && u.scheme == 'https' && (u.host == _site || u.host.endsWith('.surveyxdigital.com')) ? v : null;
  }

  static CommunityFeed? fromJson(Object? j) {
    if (j is! Map || j['enabled'] != true) return null;
    final app = j['app'], links = j['links'], stats = j['stats'], qs = j['questions'];
    if (app is! Map || links is! Map) return null;
    final join = _url(links['join']), browse = _url(links['questions']);
    if (join == null || browse == null) return null;
    final questions = <CommunityQuestion>[];
    if (qs is List) {
      for (final q in qs.take(3)) {
        if (q is! Map) continue;
        final url = _url(q['url']);
        final title = q['title'];
        if (url == null || title is! String) continue;
        questions.add(
          CommunityQuestion(
            title: title,
            url: url,
            answers: q['answers'] is int ? q['answers'] as int : 0,
            solved: q['solved'] == true,
          ),
        );
      }
    }
    return CommunityFeed(
      topicName: app['topicName'] is String ? app['topicName'] as String : 'Surveying',
      questions: questions,
      join: join,
      browse: browse,
      members: stats is Map && stats['members'] is int ? stats['members'] as int : 0,
      questionCount: stats is Map && stats['questions'] is int ? stats['questions'] as int : 0,
    );
  }
}

/// Questions for [program] from the website; null when offline or switched off in the admin
Future<CommunityFeed?> loadCommunity(String program, {http.Client? client}) async {
  final c = client ?? http.Client();
  try {
    final r = await c
        .get(Uri.https(_site, '/api/community/app-feed', {'app': communityAppId(program)}))
        .timeout(const Duration(seconds: 8));
    if (r.statusCode != 200) return null;
    return CommunityFeed.fromJson(jsonDecode(r.body));
  } catch (_) {
    return null;
  } finally {
    if (client == null) c.close();
  }
}

/// Counts for Admin → Community → Join prompts → Inside the apps; no personal data
void _count(String event) {
  unawaited(
    http
        .post(
          Uri.https(_site, '/api/growth/prompts'),
          headers: {'Content-Type': 'text/plain'},
          body: jsonEncode({'prompt': 'app', 'event': event}),
        )
        .timeout(const Duration(seconds: 8))
        .then((_) {}, onError: (_) {}),
  );
}

/// Help → Community
Future<void> showCommunity(BuildContext context, AppInfo info) => showDialog<void>(
  context: context,
  builder: (_) => CommunityDialog(info: info),
);

class CommunityDialog extends StatefulWidget {
  const CommunityDialog({super.key, required this.info, this.feed, this.intro = false});
  final AppInfo info;

  /// The one-time invitation after an update: "Join the community" and "Not now"
  final bool intro;

  /// For tests: the feed to show instead of asking the website
  final Future<CommunityFeed?>? feed;

  @override
  State<CommunityDialog> createState() => _CommunityDialogState();
}

class _CommunityDialogState extends State<CommunityDialog> {
  late final Future<CommunityFeed?> _feed = widget.feed ?? loadCommunity(widget.info.program);

  void _open(String url) {
    _count('clicked');
    Navigator.of(context).pop();
    widget.info.openUrl(url);
  }

  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context);
    return Dialog(
      key: const ValueKey('community'),
      clipBehavior: Clip.antiAlias,
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 460),
        child: FutureBuilder<CommunityFeed?>(
          future: _feed,
          builder: (context, snap) {
            final f = snap.data;
            final loading = snap.connectionState != ConnectionState.done;
            return SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                crossAxisAlignment: CrossAxisAlignment.stretch,
                children: [
                  Container(
                    padding: const EdgeInsets.fromLTRB(20, 20, 20, 18),
                    // the SurveyX navy with its gold, as in every program's title bar
                    decoration: const BoxDecoration(
                      color: _navy,
                      border: Border(bottom: BorderSide(color: _gold, width: 3)),
                    ),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          widget.intro ? 'NEW IN ${widget.info.name.toUpperCase()}' : 'SURVEYX COMMUNITY',
                          style: t.textTheme.labelSmall?.copyWith(
                            color: _gold,
                            letterSpacing: 1.4,
                            fontWeight: FontWeight.w600,
                          ),
                        ),
                        const SizedBox(height: 6),
                        Text(
                          widget.intro ? 'Join the SurveyX community' : 'Surveyors helping surveyors',
                          style: t.textTheme.titleLarge?.copyWith(color: Colors.white, fontWeight: FontWeight.w700),
                        ),
                        const SizedBox(height: 6),
                        Text(
                          'Ask, answer and share with working surveyors.',
                          style: t.textTheme.bodyMedium?.copyWith(color: Colors.white.withValues(alpha: 0.78)),
                        ),
                      ],
                    ),
                  ),
                  if (loading) const LinearProgressIndicator(minHeight: 2),
                  Padding(
                    padding: const EdgeInsets.fromLTRB(20, 16, 20, 4),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        if (f != null && f.questions.isNotEmpty) ...[
                          Text(
                            '${f.topicName.toUpperCase()} QUESTIONS',
                            style: t.textTheme.labelSmall?.copyWith(
                              color: t.colorScheme.onSurfaceVariant,
                              letterSpacing: 1.1,
                              fontWeight: FontWeight.w600,
                            ),
                          ),
                          const SizedBox(height: 8),
                          for (final q in f.questions)
                            Padding(
                              padding: const EdgeInsets.only(bottom: 8),
                              child: Material(
                                shape: RoundedRectangleBorder(
                                  borderRadius: BorderRadius.circular(12),
                                  side: BorderSide(color: t.colorScheme.outlineVariant),
                                ),
                                child: InkWell(
                                  borderRadius: BorderRadius.circular(12),
                                  onTap: () => _open(q.url),
                                  child: Padding(
                                    padding: const EdgeInsets.all(12),
                                    child: Column(
                                      crossAxisAlignment: CrossAxisAlignment.start,
                                      children: [
                                        Text(
                                          q.title,
                                          style: t.textTheme.bodyMedium?.copyWith(fontWeight: FontWeight.w600),
                                        ),
                                        const SizedBox(height: 4),
                                        Text(
                                          '${q.solved ? '✓ Solved · ' : ''}${q.answers} ${q.answers == 1 ? 'answer' : 'answers'}',
                                          style: t.textTheme.bodySmall?.copyWith(
                                            color: q.solved
                                                ? (t.brightness == Brightness.dark
                                                      ? const Color(0xFF34D399)
                                                      : const Color(0xFF047857))
                                                : t.colorScheme.onSurfaceVariant,
                                          ),
                                        ),
                                      ],
                                    ),
                                  ),
                                ),
                              ),
                            ),
                        ],
                        if (!loading)
                          for (final line in [
                            'Ask about ${widget.info.name}, field methods or CAD, and get answers from working surveyors',
                            'Share your LISP routines, templates and resources',
                            'Free: one SurveyX account for the website, programs and community',
                          ])
                            Padding(
                              padding: const EdgeInsets.only(bottom: 6),
                              child: Row(
                                crossAxisAlignment: CrossAxisAlignment.start,
                                children: [
                                  const Padding(
                                    padding: EdgeInsets.only(top: 6, right: 10),
                                    child: CircleAvatar(radius: 3.5, backgroundColor: _gold),
                                  ),
                                  Expanded(
                                    child: Text(
                                      line,
                                      style: t.textTheme.bodySmall?.copyWith(color: t.colorScheme.onSurfaceVariant),
                                    ),
                                  ),
                                ],
                              ),
                            ),
                      ],
                    ),
                  ),
                  Padding(
                    padding: const EdgeInsets.fromLTRB(20, 8, 20, 16),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.stretch,
                      children: [
                        FilledButton(
                          key: const ValueKey('community-join'),
                          style: FilledButton.styleFrom(
                            backgroundColor: _gold,
                            foregroundColor: const Color(0xFF171802),
                          ),
                          onPressed: loading ? null : () => _open(f?.join ?? communityUrl(widget.info.program)),
                          child: Text(
                            widget.intro ? 'Join the community' : (f == null ? 'Open the community' : 'Join free'),
                          ),
                        ),
                        if (f != null && !widget.intro) ...[
                          const SizedBox(height: 8),
                          OutlinedButton(
                            onPressed: () => _open(f.browse),
                            child: Text('Browse ${f.topicName} questions'),
                          ),
                        ],
                        Align(
                          alignment: Alignment.centerRight,
                          child: TextButton(
                            onPressed: () {
                              if (widget.intro) _count('closed');
                              Navigator.of(context).pop();
                            },
                            child: Text(widget.intro ? 'Not now' : 'Close'),
                          ),
                        ),
                      ],
                    ),
                  ),
                ],
              ),
            );
          },
        ),
      ),
    );
  }
}

/// One note, after the second finished export of a run: "Nice work. Got a question?"
class CommunityNudge {
  static int _moments = 0;
  static bool _shown = false;

  /// For tests
  static void reset() {
    _moments = 0;
    _shown = false;
  }

  /// Call after a file has been saved; [messenger] shows the note
  static void moment(ScaffoldMessengerState messenger, BuildContext context, AppInfo info) {
    _moments++;
    if (_moments < 2 || _shown) return;
    _shown = true;
    _count('shown');
    // after the "saved" message has been read
    Future<void>.delayed(const Duration(milliseconds: 4500), () {
      if (!messenger.mounted) return;
      messenger.showSnackBar(
        SnackBar(
          key: const ValueKey('community-note'),
          behavior: SnackBarBehavior.floating,
          duration: const Duration(seconds: 10),
          content: Text('Nice work. Got a question? Ask surveyors who use ${info.name}.'),
          action: SnackBarAction(
            label: 'Community',
            onPressed: () {
              _count('clicked');
              if (context.mounted) showCommunity(context, info);
            },
          ),
        ),
      );
    });
  }
}

/// Once per person and program, the first time the updated program opens: the community window
/// inviting them to join. Twenty seconds in, never over another window or the tour, and never
/// in tests (only the real program's binding starts it).
class CommunityIntro {
  static const _key = 'sx.community.intro';
  static bool _started = false;

  static void schedule(BuildContext context, AppInfo info, {Duration wait = const Duration(seconds: 20)}) {
    if (_started || WidgetsBinding.instance is! WidgetsFlutterBinding) return;
    _started = true;
    unawaited(_run(context, info, wait));
  }

  static Future<void> _run(BuildContext context, AppInfo info, Duration wait) async {
    try {
      final prefs = await SharedPreferences.getInstance();
      if (prefs.getBool(_key) == true) return;
      for (var i = 0; i < 20; i++) {
        await Future<void>.delayed(wait);
        if (!context.mounted) return;
        // another window (the tour, an update notice, a dialog) is open: wait for it
        if (!(ModalRoute.of(context)?.isCurrent ?? true)) continue;
        await prefs.setBool(_key, true);
        _count('shown');
        if (!context.mounted) return;
        await showDialog<void>(
          context: context,
          builder: (_) => CommunityDialog(info: info, intro: true),
        );
        return;
      }
    } catch (_) {
      // no settings store (or a test): no invitation
    }
  }
}
