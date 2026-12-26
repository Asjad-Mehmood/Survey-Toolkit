// Apps with a trial (the website's docs/TOOLKIT-APPS.md, phase 2): each account may use them for a
// set time; then they stay closed until SurveyX gives access. The website keeps the count
// (/api/toolkit/access); the Toolkit reports about a minute of use at a time while the program is
// open, and asks for access for the user.
import 'package:flutter/foundation.dart';

enum TrialStage { trial, ended, granted, locked }

/// One app's trial for this account, as the website gives it
@immutable
class TrialState {
  const TrialState({
    required this.app,
    required this.stage,
    required this.minutes,
    required this.minutesLeft,
    required this.usedMinutes,
    this.request,
    this.askAgainAt,
    this.note,
  });

  final String app;
  final TrialStage stage;
  final int minutes;
  final int minutesLeft;
  final int usedMinutes;

  /// 'pending' or 'declined'
  final String? request;

  /// After a "no", when the user may ask again
  final DateTime? askAgainAt;

  /// SurveyX's note with its answer
  final String? note;

  /// The Toolkit doesn't open it
  bool get blocks => stage == TrialStage.ended || stage == TrialStage.locked;

  bool get pending => request == 'pending';

  /// May the user ask for access now?
  bool canAsk(DateTime now) =>
      stage == TrialStage.ended && !pending && (askAgainAt == null || !now.isBefore(askAgainAt!));

  static int _int(Object? v) => v is int ? v : (v is num ? v.round() : 0);

  static TrialState? from(Object? j) {
    if (j is! Map) return null;
    final app = j['app'], stage = TrialStage.values.asNameMap()[j['state']];
    if (app is! String || stage == null) return null;
    final req = j['request'], note = j['note'];
    return TrialState(
      app: app,
      stage: stage,
      minutes: _int(j['minutes']),
      minutesLeft: _int(j['minutesLeft']),
      usedMinutes: _int(j['usedMinutes']),
      request: req == 'pending' || req == 'declined' ? req as String : null,
      askAgainAt: j['askAgainAt'] is String ? DateTime.tryParse(j['askAgainAt'] as String) : null,
      note: note is String && note.trim().isNotEmpty ? note.trim() : null,
    );
  }

  Map<String, Object?> toJson() => {
    'app': app,
    'state': stage.name,
    'minutes': minutes,
    'minutesLeft': minutesLeft,
    'usedMinutes': usedMinutes,
    'request': ?request,
    if (askAgainAt != null) 'askAgainAt': askAgainAt!.toIso8601String(),
    'note': ?note,
  };
}

/// "45 min", "2 h 5 min", "3 days"
String minutesText(int m) {
  if (m < 60) return '$m min';
  if (m % 1440 == 0) return m == 1440 ? '1 day' : '${m ~/ 1440} days';
  final h = m ~/ 60, r = m % 60;
  return r == 0 ? '$h h' : '$h h $r min';
}

/// The line on an app's card; null for an app without a trial
String? trialLine(int? trialMinutes, TrialState? s, {required bool signedIn}) {
  if (trialMinutes == null) return null;
  if (!signedIn) return 'Trial: ${minutesText(trialMinutes)}. Sign in to use it.';
  if (s == null) return 'Trial: ${minutesText(trialMinutes)} of use, then ask for access';
  return switch (s.stage) {
    TrialStage.granted => null,
    TrialStage.trial => 'Trial: ${minutesText(s.minutesLeft)} left of ${minutesText(s.minutes)}',
    TrialStage.locked => 'Closed by SurveyX for this account',
    TrialStage.ended =>
      s.pending
          ? 'Trial used up. Access requested: we\'ll email you.'
          : s.request == 'declined'
          ? 'Trial used up. Your request was declined.'
          : 'Trial used up. Ask for access to keep using it.',
  };
}
