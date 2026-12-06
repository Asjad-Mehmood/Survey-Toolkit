import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:survey_toolkit/src/account/api.dart';

Api _api(int status, Object body) => Api(
  base: 'https://example.test',
  client: MockClient((_) async => http.Response(body is String ? body : jsonEncode(body), status)),
);

Future<String> _message(Api api) async {
  try {
    await api.call('GET', '/api/auth/me');
  } on ApiError catch (e) {
    return e.message;
  }
  return '';
}

void main() {
  test('the website\'s own error message', () async {
    expect(await _message(_api(400, {'error': 'Wrong password'})), 'Wrong password');
  });

  test('the host\'s error object (site paused or down) is a message, not a crash', () async {
    final m = await _message(
      _api(402, {
        'error': {'code': 'DEPLOYMENT_DISABLED', 'message': 'This deployment is paused'},
      }),
    );
    expect(m, contains('This deployment is paused'));
    expect(m, contains('Try again later'));
  });

  test('an HTML or empty reply', () async {
    expect(await _message(_api(503, '<html>down</html>')), 'The server answered 503.');
    expect(
      await _message(
        _api(500, {
          'error': {'code': 'X'},
        }),
      ),
      'The server answered 500.',
    );
  });
}
