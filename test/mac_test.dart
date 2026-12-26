// The Toolkit on a Mac: no Windows programs; the web apps, Auto Drafting and Project Folder Manager
// open in its window; files a web app saves are handed over (app_view_mac.dart).
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:path/path.dart' as p;
import 'package:survey_toolkit/src/screens/tools_screen.dart';
import 'package:survey_toolkit/src/toolkit/detect.dart';
import 'package:survey_toolkit/src/workspace/app_view_mac.dart';

import 'fakes.dart';

void main() {
  testWidgets('Home on a Mac: what works here, what needs Windows; Open shows the app in the window', (t) async {
    final h = Harness(site: FakeSite(), store: signedInStore(), mac: true);
    await t.pumpWidget(h.app);
    await settle(t);
    expect(find.text('On this Mac'), findsOneWidget);
    expect(find.text('Work on this Mac'), findsOneWidget);
    expect(find.text('Need a Windows PC'), findsOneWidget);
    expect(find.text('In the Toolkit'), findsNWidgets(5));
    expect(find.text('Needs Windows'), findsOneWidget);
    expect(find.text('Runs inside AutoCAD for Windows'), findsOneWidget);
    expect(find.text('The web app, inside the Toolkit'), findsNWidgets(3));
    expect(find.text('Part of the Toolkit on a Mac'), findsNWidgets(2));
    // nothing to install, update or uninstall
    expect(find.text('Install'), findsNothing);
    expect(find.text('Update'), findsNothing);
    expect(find.text('Updates'), findsNothing);
    expect(h.site.reports, isEmpty, reason: 'no PC report: nothing is installed on a Mac');

    await t.tap(find.text('Open').first);
    await settle(t);
    expect(h.views.map((v) => v.app.id), contains('excel-to-kml'));
  });

  test('a Mac finds no Windows programs', () async {
    const d = NoProgramsDetector();
    expect(await d.hasAutocad(), isFalse);
  });

  test('a Mac card says where the tool runs', () {
    final h = Harness(site: FakeSite(), store: signedInStore(), mac: true);
    final roadpro = h.model.tools.firstWhere((t) => t.id == 'roadpro');
    expect(macAppOf(roadpro), isNull);
    expect(macLine(roadpro), 'Runs inside AutoCAD for Windows');
    final slope = h.model.tools.firstWhere((t) => t.id == 'slope');
    expect(macAppOf(slope)!.id, 'slope');
    expect(
      Places.mac({'HOME': '/Users/me'}).toolkit,
      p.join('/Users/me', 'Library', 'Application Support', 'Survey Toolkit'),
    );
  });

  test('a file a web app saves is read, with a safe name', () {
    final m = readSaveMessage(
      jsonEncode({
        'name': '../../Points.kml',
        'data': 'data:application/vnd.google-earth.kml+xml;base64,${base64Encode(utf8.encode('<kml/>'))}',
      }),
    )!;
    expect(m.name, 'Points.kml');
    expect(utf8.decode(m.bytes!), '<kml/>');
    expect(readSaveMessage(jsonEncode({'name': 'a.txt', 'error': 'TypeError'}))!.error, 'TypeError');
    expect(readSaveMessage('not json'), isNull);
    expect(readSaveMessage(jsonEncode({'name': 'a', 'data': 'https://evil.example/x'})), isNull);
    expect(readSaveMessage(jsonEncode({'name': 'a', 'data': 'data:text/plain,hello'})), isNull);
    expect(safeFileName(''), 'download');
    expect(safeFileName('..'), 'download');
    expect(safeFileName(r'C:\x\report:1?.pdf'), 'report1.pdf');
  });
}
