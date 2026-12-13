import 'package:flutter_test/flutter_test.dart';

import 'package:survey_toolkit/src/support/community.dart';

void main() {
  test('reads the website feed and only keeps website links', () {
    final f = CommunityFeed.fromJson({
      'enabled': true,
      'app': {'topicName': 'Earthworks & volumes'},
      'stats': {'members': 120, 'questions': 80},
      'questions': [
        {
          'title': 'Cut and fill?',
          'url': 'https://community.surveyxdigital.com/q/1?from=app-x',
          'answers': 2,
          'solved': true,
        },
        {'title': 'Elsewhere', 'url': 'https://evil.example/q', 'answers': 1},
      ],
      'links': {
        'join': 'https://www.surveyxdigital.com/register?next=%2Fsurveying-community',
        'questions': 'https://community.surveyxdigital.com/surveyor-questions-and-answers?tag=x',
      },
    })!;
    expect(f.topicName, 'Earthworks & volumes');
    expect(f.questions.map((q) => q.title), ['Cut and fill?']);
    expect(f.questions.first.solved, isTrue);
    expect(f.members, 120);
  });

  test('switched off or broken feeds give nothing', () {
    expect(CommunityFeed.fromJson({'enabled': false}), isNull);
    expect(
      CommunityFeed.fromJson({
        'enabled': true,
        'app': {},
        'links': {'join': 'http://x', 'questions': 'y'},
      }),
      isNull,
    );
    expect(CommunityFeed.fromJson('nope'), isNull);
  });

  test('community links name the program', () {
    expect(communityUrl('folder-manager'), contains('from=app-project-folder-manager'));
    expect(communityAppId('slope'), 'slope');
  });
}
