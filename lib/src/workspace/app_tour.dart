// The Toolkit's guided tour: the sidebar, Home and the buttons, one at a time. Shown the first time
// the Toolkit opens and again after an update; Help → Take the tour shows it any time. Each app has
// its own tour too, the first time it is opened here.
import '../brand.dart';
import '../state/store.dart';
import '../ui/tour.dart';

const _key = 'tour';

/// Not yet seen in this version
bool tourDue(Store store) => store.readJson(_key)?['seen'] != appVersion;

/// Seen in an earlier version (so this is an update)
bool tourAfterUpdate(Store store) {
  final seen = store.readJson(_key)?['seen'];
  return seen is String && seen != appVersion;
}

void tourSeen(Store store) => store.writeJson(_key, {'seen': appVersion});

List<TourStep> toolkitTour({required bool updated}) => [
  TourStep(
    '',
    updated ? '$appName $appVersion' : 'Welcome to the $appName',
    updated
        ? 'The $appName has been updated. A quick look round, old and new: Next to go on, Skip to close.'
        : 'All your survey programs in one window, signed in and kept up to date. A quick look round: Next to '
              'go on, Skip to close. It is in Help whenever you want it again.',
  ),
  const TourStep('nav-home', 'Home', 'Your tools, updates and what happened lately (Ctrl+1).'),
  const TourStep(
    'nav-excel-to-kml',
    'Excel to KML',
    'Survey points from Excel or CSV to Google Earth, with every coordinate system (Ctrl+2).',
  ),
  const TourStep('nav-traverse', 'Traverse & Level', 'Traverse and level runs adjusted and checked (Ctrl+3).'),
  const TourStep('nav-slope', 'Slope Calculator', 'Slopes, crossfalls and level runs (Ctrl+4).'),
  const TourStep(
    'nav-auto-draft',
    'Auto Drafting',
    'Survey points with field codes to a finished CAD drawing, PDF and LandXML (Ctrl+5).',
  ),
  const TourStep('nav-folder-manager', 'Project Folder Manager', 'Every project folder in its place (Ctrl+6).'),
  const TourStep('nav-roadpro', 'RoadPro', 'Road design inside AutoCAD: install it and open it from here (Ctrl+7).'),
  const TourStep(
    'tools',
    'Your tools',
    'Each program with its version: install, update, open or remove it. All, Installed or Updates only.',
  ),
  const TourStep('updates', 'Updates', 'New versions are checked every few hours; update all in one go, or check now.'),
  const TourStep('search', 'Search', 'Find a tool by its name.'),
  const TourStep('theme', 'Light or dark', 'Switch between light and dark.'),
  const TourStep('nav-help', 'Help', 'What\'s new, the guide, shortcuts, report a problem, and this tour again (F1).'),
  const TourStep('nav-settings', 'Settings', 'Your account, updates, start with Windows and more (Ctrl+,).'),
  const TourStep('account', 'Your account', 'Who is signed in: every program in the Toolkit uses it.'),
];
