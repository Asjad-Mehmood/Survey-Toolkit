# Survey Toolkit: plan

**Goal:** one program a surveyor downloads once. They sign in with their SurveyX Digital account,
install any of the five tools with one click, and from then on every tool updates itself when a
new version is published.

**Approach: a separate test.** If the test is stopped, deleting this repository and the
website's Toolkit folders and tables leaves everything exactly as before.

## Separation

| Area | Kept separate by |
| --- | --- |
| Code | This repository only. Nothing is added to the five product repositories. |
| Website pages | Only under `/toolkit-beta`: noindex, not in the sitemap or menu, testers only |
| Website API | Only under `/api/toolkit/*`. Existing routes are not changed. |
| Database | Three tables of its own (`toolkit_testers`, `toolkit_devices`, `toolkit_events`), created on first use like `slope_jobs`: no migration, no other table changed |
| Download counts | Their own type, `toolkit` |
| Users | A beta allowlist, managed in Admin. Everyone else sees "The beta is closed". |
| Releases | GitHub **pre-releases**, v0.x. The products' "latest" links never change. |
| On the PC | `%LOCALAPPDATA%\Survey Toolkit`. Products are installed with their official installers, checked by SHA-256. |
| Front page | The animated options are previewed on `/toolkit-beta/home-options`. The real home page is unchanged until launch. |
| Risk | Power is added in steps: look only (T2), install on a click (T3), automatic (T5) |

## Phases

Each phase is one pull request, merged only when the owner says "Merge".

### T0: Research

For each tool: how to find it on a PC, install it, update it, open it and remove it. Done in
[TOOLS.md](TOOLS.md), and checked on GitHub's Windows machines by `tool/probe_tools.ps1` (the
**Probe** workflow): it downloads every tool, checks its SHA-256, installs it silently, reads the
installed version, and uninstalls it again.

**Done when:** the Probe workflow passes and TOOLS.md has no open questions except those that
need a real PC (AutoCAD).

### T1: Version feed on the website

- `GET /api/toolkit/feed`: all five tools in one JSON file. For each: id, name, platform,
  latest version, release date, download URL, size, SHA-256, release notes link.
  - The three Windows programs come from their own `latest.json` and GitHub release, cached for
    10 minutes.
    If GitHub's API can't be read, `latest.json` alone still gives the version, SHA-256 and
    the installer's address.
  - RoadPro and Project Folder Manager: the version from the website's `lib/roadpro.ts` and
    `lib/folderManager.ts`. The server downloads each zip and hashes it (kept for an hour), so
    there is nothing to update by hand.
  - A tool that can't be checked gets no download, only a problem.
- `POST /api/toolkit/event`: the Toolkit reports installed, updated or failed, with the reason.
  Stored in `ToolkitEvent`.
- `GET /api/toolkit/me`: is this account a tester? Uses the same sign-in token as Slope
  Calculator. Admins always are.
- `GET/POST/DELETE /api/toolkit/testers`: the beta list, admins only (the Admin screen is T6).

Built in website PR #97.

**Done when:** the feed is right for all five tools (tests), and the website's existing tests
still pass with no change to existing routes.

### T2: The Toolkit program, look only (v0.1)

A Flutter Windows program reusing Slope Calculator's sign-in, theme and self-update code.

- Sign in first. Testers only.
- **Tools** page: a card per tool with its name, platform, **installed version → latest
  version**, a status (*Not installed*, *Up to date*, *Update available*), release notes and
  **Open**.
- Install and Update buttons open the official download page. **Nothing on the PC is changed.**
- The Toolkit updates itself, from its own pre-releases.

**Done when:** testers see the right status for every tool on their own PCs.

**As built:** this repository's Flutter program. The sign-in comes first, then
`/api/toolkit/me`, then the Tools page.

- **What is installed:** read with `reg.exe` and from the files under AppData.
- **The tool list:** the website's feed, with a built-in list as a fallback, so the Toolkit can
  look on the PC before it has ever reached the website.
- **Reports:** each check sends the PC and its installed versions to `/api/toolkit/event`.
- **Self-update:** from the Toolkit's own pre-releases.
- **Tests:** 54 automatic tests, including every screen at 5 sizes × 3 text sizes × light and
  dark.
- **The Windows check:** installs the Toolkit, installs the real tools from their official
  downloads, and checks that the Toolkit finds each one with the right version. It does this with
  `SurveyToolkit.exe --detect=<file>`, which looks, writes JSON and closes.

### T3: Install and update on a click (v0.2)

- Download to `%LOCALAPPDATA%\Survey Toolkit\downloads`, check the SHA-256 (refuse if it
  differs), then run the official installer silently.
- If the tool is open: "Close Excel to KML to update" and wait. The installers would close it by
  force (TOOLS.md).
- **RoadPro:** install as an AutoCAD bundle, so AutoCAD loads it by itself with no APPLOAD step.
- **Project Folder Manager:** unzip into the Toolkit's folder, keeping the user's settings file,
  and add a Start menu shortcut.
- If anything fails, the old version stays and the card says why. A log file is kept for support.
- **Uninstall** on each card, using the tool's own uninstaller.

**Done when:** every tool installs, updates and uninstalls cleanly on a test PC and in the
Windows CI test.

**As built:** `lib/src/toolkit/installer.dart`, with the Install, Update and Uninstall buttons and a
progress bar on each card. One job runs at a time, and each job is reported to
`/api/toolkit/event`.

- **Download addresses:** only `www.exceltokml.com` and `github.com/Asjad-Mehmood/…/releases/download/…`.
- **Files inside a zip:** they can't reach outside their folder.
- **Settings:** the settings file in `keep` is never overwritten.
- **Tests:** 86 automatic tests.
- **The Windows check:** builds a feed from the real downloads. The Toolkit then installs all
  five tools, updates Slope Calculator 1.0.2 to the latest, refuses while Slope Calculator is
  open, refuses a wrong SHA-256, and finds every version. It removes RoadPro and Project Folder
  Manager, keeping the settings file.
- **Left for a PC with AutoCAD (T9):** whether SECURELOAD asks about a bundle in `%APPDATA%`.

### T4: Workspace, every web app in one window

The Toolkit becomes a workspace, like the Microsoft 365 app.

**What it has:**
- **A sidebar** with **Home** (the Tools page) and the three web apps: **Excel to KML**
  (`/app`), **Traverse & Level** (`/traverse/app`) and **Slope Calculator**
  (`/slope-calculation/app`).
- **Each app inside the window:** it opens in the Toolkit's own window (Microsoft Edge WebView2,
  built into Windows 10 and 11). It stays open in the background when you switch, like a tab.
- **Google's app grid** in the header, and **Ctrl+1 to Ctrl+4**, to jump between them.
- **Signed in already:** the Toolkit asks the website for a **single-use code** (POST
  `/api/toolkit/handoff`, testers only), good for 60 seconds and only for those three
  addresses. The window opens it and is signed in with a session of its own. The long-lived
  sign-in never goes into an address. If there's no code (offline), the app shows its own
  sign-in.
- **Each app's toolbar:** Back, Reload, Open in your browser, and **Windows app** when that
  tool's program is installed.
- **Links off the website** open in the browser.
- **The last app** opened comes back next time.
- **Signing out** clears every app window's sign-in. The uninstaller removes the windows'
  browser data.

**Left out on purpose:** RoadPro (it runs inside AutoCAD) and Project Folder Manager (a Windows
HTML application). They stay on Home.

**The live website** gets no app switcher in this phase, to keep the test separate. That can come
at launch (T10).

**Done when:** the three apps work inside the Toolkit, signed in, on a test PC, and the Windows
check shows a web app drawn inside the window.

### T5: Automatic updates (v0.4)

- Checks when it starts and every 4 hours while open.
- **Start with Windows**, in the tray. Off by default.
- Each tool can be set to **Automatic** or **Ask me**.
- A notification after each update, for example "RoadPro updated to 3.5".
- **Excel to KML and Traverse & Level open themselves after a silent install**, so until they
  have the `/NOLAUNCH` switch (see "Product changes" below), their automatic updates run only
  when the user opens them from the Toolkit. Opening them then is what the user wanted anyway.

**Done when:** a new version of any tool reaches a test PC with nobody pressing anything.

**As built (v0.4):**

- **When:** as the Toolkit opens (once a tester is signed in), every 4 hours while it runs (in
  the tray too), from the tray's **Check for updates now**, and with **Check again** on Home.
  Each check reads the feed, looks on the PC, then updates every tool that is due, one at a time,
  with the same download, SHA-256 check and installer as the Update button.
- **Automatic** (the default) **or Ask me**, per tool, in the new **Updates** section on Home.
  Only tools that are installed are updated: nothing is ever installed by itself.
- **A tool that is open** is never updated. Nothing is shown on its card; it is tried again
  after 30 minutes. The card says "Updates by itself when it isn't open".
- **A failed update** is tried at the next check. After 3 failures at the same version the
  Toolkit stops, sends one notification, and leaves it to the Update button.
- **Excel to KML and Traverse & Level** (set to Automatic): opening them from the Toolkit (their
  card's Open, or the workspace's Windows app button) updates them first, and their installer
  opens the new version.
- **From v0.6.3** the feed can give a tool **quiet install switches** (`quietArgs`, for example
  `["/S", "/NOLAUNCH"]`). The Toolkit then installs it with them and updates it in the background
  like the others. The website gives them only for installers that have the switch: Excel to KML
  from 4.4.3 and Traverse & Level from 2.1.1. Older Toolkits don't read `quietArgs`, so they keep
  updating these two when opened.
- **Notifications** come from the Toolkit's tray icon, so Windows 10 and 11 show them as ordinary
  notifications: "Slope Calculator updated to 1.0.3", or "Updated: …" for several.
- **The tray icon** (the Windows program's own, `windows/runner/tray.cpp`): click to open; right
  click for Open, Check for updates now and Quit.
- **Start with Windows and keep running in the tray**, off by default: a `SurveyToolkit` value
  under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` that starts it with `--tray` (no
  window). With it on, closing the window keeps the Toolkit in the tray, and says so the first
  time. Opening the Toolkit again shows the window. The uninstaller removes the value.
- **The Toolkit's own update** is looked for with each check too, and asked about once per
  version, with a notification in case the window is hidden.
- **The website is told** of each automatic update (`message: "automatic"`) for Admin (T6).
- **Tests:** the rules, the scheduler, retries, giving up, Ask me, open-to-update, the Updates
  section and the switch. The Windows check runs the automatic update once (`--auto-update`) on a
  real PC: Slope Calculator 1.0.2 is updated by itself, Excel to KML and a tool set to Ask me wait,
  nothing opens; then Start with Windows, the hidden start, the second start showing the window,
  and closing into the tray.

### T6: Admin

A separate **Toolkit (beta)** tab in the website's Admin:

- testers: add and remove;
- PCs: each tester's PCs and the tool versions on each;
- updates done and failed, with the reason;
- Toolkit downloads.

**As built (website PR #97):** a page of its own, **`/toolkit-beta/admin`**, in the main Admin's
frame and sign-in, rather than a tab inside `app/admin`, so the main Admin is unchanged and the
test can be removed without touching it. Admins only; signed out goes to the sign-in, anyone else
gets "not found"; never indexed. A link to it from the main Admin can come at launch (T10).

- **Overview:** testers, PCs seen in 7 days, updates and failures in 30 days (and how many were
  automatic), Toolkit downloads (from its GitHub releases), each tool's latest version against
  the testers' PCs, the latest failures.
- **Testers:** add (with a note) and remove; whether they have an account yet, their PCs, last
  sign-in, who added them.
- **PCs:** Windows, Toolkit and tool versions per PC (older ones marked), last seen, the PC's own
  activity; forget a PC.
- **Activity:** the newest 300 events, filtered by failed, automatic, updated, installed,
  uninstalled and tool, with the reason.
- `GET /api/toolkit/admin` and `DELETE /api/toolkit/admin?device=` (admins only); no new tables.

### T7: Automatic tests

On GitHub's Windows machines, on every change:

1. install the Toolkit;
2. install all five tools through it;
3. install an older version of one tool and check that the Toolkit updates it;
4. give it a wrong SHA-256 and check that it refuses;
5. keep a tool open and check that it waits;
6. uninstall everything and check that the PC is clean.

Screenshots of each step are kept as an artifact. There are also unit tests for the feed and
status logic.

**As built:** the **Check** workflow's Windows job (`tool/windows_check.ps1`) on every push and
pull request, 17 steps on a clean Windows PC with the tools' real downloads:

1. install the Toolkit; 2. it finds no tools; 3. a feed like the website's; 4. it installs all
five; 5. it updates Slope Calculator 1.0.2; 6. it leaves an open tool alone; 7. it refuses a
wrong SHA-256; 8. it finds every version; 9. it removes RoadPro and Project Folder Manager,
keeping the settings file; 10. the automatic update with nobody pressing anything; 11. Start
with Windows and the tray; 12. the Toolkit's window; 13. a web app inside it; 14. **the Toolkit
updates itself** (its installer with `/S /UPDATE` while it is open: the old copy closes, the new
one opens, Start with Windows stays); 15. it removes the last tools; 16. uninstalling the
Toolkit removes its files, entry, Start with Windows, the web apps' sign-in, **its own sign-in
and log**, and keeps the tools; 17. **the PC is clean**: nothing in Settings > Apps, no
programs, shortcuts, start-up entry or running process; only the user's Project Folder Manager
settings file, kept on purpose. What another program's own uninstaller leaves is noted, not
failed.

- Every check is listed on the run's **summary page**, step by step; a screenshot is taken at
  each step that shows something (artifact `windows-screenshots`).
- `test/packaging_test.dart` checks that the uninstaller removes every place the Toolkit writes
  to (by the names the code and the runner use), so nothing is left on a tester's PC.
- Found by it: the uninstaller left the Toolkit's settings, with the sign-in, in
  `%APPDATA%\Excel to KML\Survey Toolkit`, and its log. It now removes both.

### T8: Hidden beta page and the front page

- `/toolkit-beta`: a product page and a Download button, for testers only.
- `/toolkit-beta/home-options`: the five animated front-page options, built to the brief. They
  have a Pause button, real versions read from the feed, reduced motion and a phone layout. The
  owner picks one.

### T9: Beta with real people

- 3 to 5 testers, for about 2 weeks.
- Test PCs: Windows 10 and 11, a PC with AutoCAD, a slow network, offline, and an antivirus
  program.
- A checklist like Slope Calculator's TESTING.md, plus the failure list in Admin.

**Ready:** [BETA.md](BETA.md) has the owner's steps before it starts (merge, Slope Calculator's
`latest.json`, publish v0.5.0, add the testers, the invitation), the PCs to cover, each tester's
checklist, the AutoCAD hand test (SECURELOAD), what to watch in Admin, and when the beta is done.
The first beta's notes are [releases/v0.5.0.md](releases/v0.5.0.md); a v0.5.1 halfway through
tests the Toolkit updating itself on the testers' PCs.

### T10: Launch, only when the owner says so

If the beta went well:

- the chosen front page goes on the real home page;
- the Toolkit becomes the main Download button;
- the product changes below are made;
- the "beta" label is removed.

If not, the Toolkit folders and tables are removed.

**As built (website PR after #104, Toolkit v1.1.0):**

- **Who:** Admin → Settings → Survey Toolkit → *Open to everyone* (on by default). On, the
  website answers every signed-in account "may use it" (`/api/toolkit/me`, download, events,
  sign-in hand-over), so installed Toolkits open for everyone without a new release. Off, it is
  the beta again: admins and the testers.
- **Page:** `exceltokml.com/toolkit`, the hub chosen for the front page, indexed and in the
  menu, footer and sitemap. Download goes through `/api/toolkit/download` to the newest release.
  `/toolkit-beta` sends visitors there.
- **Home page:** Admin → Settings → Home page → *Survey Toolkit* shows the same hub as the home
  page (only while the Toolkit is open to everyone).
- **Downloads:** a "Get them all with the Survey Toolkit" banner above every program's download.
- **The program:** no "beta" wording. v1.x tags make ordinary releases (this repository's
  "latest"); v0.x tags still make beta pre-releases.
- **Not done:** code signing (SmartScreen still warns; the page's FAQ says what to press).

**Project Folder Manager in the workspace (v1.1.0):** its repository exports `FolderManagerView`
(`package:project_folder_manager`), the whole program as one widget. The Toolkit depends on it by
git ref and shows it as the workspace's **Folders** page (Ctrl+5), next to the three web apps: no
web window, no sign-in hand-over, the same settings file as the separate program
(`%APPDATA%\Excel to KML\Project Folder Manager`). Inside the Toolkit it has no "Look for an
update": a new version comes with a new ref in `pubspec.yaml` and a Toolkit release.

## Apps switched on or off, and trials (the website's docs/TOOLKIT-APPS.md)

**Which apps:** the Toolkit shows the feed's tools only, so an app the owner switches off in
Admin → Survey Toolkit → Apps disappears from the Toolkit at its next check; a new app appears
once it has a public release. Nothing changed in the program for this.

**Trials (phase 3 of TOOLKIT-APPS.md):** an app the owner gives a trial carries
`trial: { minutes }` in the feed (Toolkits before this ignore it).

- After each check the Toolkit reads the account's trials from `/api/toolkit/access` and keeps
  them, so they are known offline too (lib/src/toolkit/trial.dart).
- The card says the time left ("Trial: 45 min left of 1 h"), "Trial used up" or "Access
  requested". Signed out, a trial app isn't opened.
- Opened from the Toolkit, its use is counted: about once a minute, while its program is running
  (`tasklist`), the Toolkit reports a minute; the website caps and de-duplicates the reports.
  Offline minutes aren't counted.
- When the trial is used up the copy that is open stays open; the Toolkit won't open it again.
  Its Open button becomes **Ask for access**: a short message to SurveyX, answered in Admin →
  Survey Toolkit → Trials and by email. A locked app says so; after a "no" the user can ask again
  from the date the website gives.
- Not enforced outside the Toolkit: the same program opened from the Start menu isn't counted
  (item 5 below).

## The Toolkit for Mac (test)

A Mac test build, asked for by the owner on 26 Dec 2026. Built by `.github/workflows/mac.yml` on
every push to main and the work branch; the .dmg is on the run's page (artifact
`SurveyToolkit-mac-test`, kept 30 days). Not a release: no tag, nothing published.

- **What it does on a Mac:** the account and sign-in, Excel to KML, Traverse & Level and Slope
  Calculator's web apps inside the window (Safari's engine, `app_view_mac.dart`, same rules as
  WebView2: the website stays inside, other pages and email open in the browser, files the web
  apps save are offered with a Save dialog), Auto Drafting and Project Folder Manager (already
  Mac-ready), trials, Help and Community. ⌘1 to ⌘7 and ⌘, as Ctrl on Windows.
- **What it doesn't:** the Windows programs without a Mac version aren't installed, updated or opened; Home marks them
  "Windows only" / "Needs Windows" and offers their page. RoadPro says it runs in AutoCAD for
  Windows. No tray, no start at sign-in, no self-update, no report of installed programs.
- **Tools with a Mac version** (Terrain & Sections from 0.3.0): the website's feed gives the
  tool a `mac` entry (a zip of the .app, its SHA-256 and the app's name, from the release's
  `SurveyXTerrainSections-mac.zip` and `latest-mac.json`). The Toolkit installs it into
  `~/Applications` (no administrator password), checks the download's SHA-256, unpacks it with
  Apple's `ditto` beside it, checks the app's name and version in its Info.plist, then swaps it in.
  It finds a copy in `~/Applications` or `/Applications`, offers Update when the feed's version is
  newer, never replaces an app that is open (quit it with ⌘Q first), opens it as Finder does
  (`open`), counts trial use while it's open, and removes only a copy in `~/Applications`. The
  card says "Mac app" and has the same Install, Update and Open buttons as on Windows.
- **Its files:** `~/Library/Application Support/Survey Toolkit` (the log), the Mac's place for
  what `%LOCALAPPDATA%\Survey Toolkit` is on a PC. No sandbox; network client only.
- **Opening it:** ad hoc signed, not with an Apple Developer ID, so macOS asks the first time:
  right-click Survey Toolkit in Applications → Open, or System Settings → Privacy & Security →
  Open Anyway.
- **Owner decisions before a Mac release:** an Apple Developer ID (99 USD a year) to sign and
  notarize, so it opens without the warning; Mac self-update; whether the Mac build joins the
  v1.x releases.

## A professional look (D0 to D4)

The first look was sized like a phone app: 46 px buttons, 14.5 px semi-bold text, a big banner,
heavy cards. 200+ surveyors now use it on office PCs, so it becomes a calm desktop program in the
style of Windows 11, with the logo's navy as the one action colour.

- **D0, design first.** Screenshots of every screen (docs/screenshots) for the owner to approve.
- **D1, the design system and the frame** (lib/src/ui/theme.dart, widgets.dart, workspace_shell.dart):
  13 px Inter text, 32 px controls, 6–8 px corners, thin lines, grey page and white panels, gold
  only for an update; a hover instead of ink ripples. A labelled sidebar (icons only when narrow)
  with Settings and the account at its foot; a 48 px bar on every page.
  Home is one list of tools, a row each, with one button for what to do next and a ⋯ menu for
  the rest. Settings holds the theme, Updates, the account and About. *Done with D0.*
- **D2, the other screens:** sign-in, the closed-beta screen, RoadPro's page and the dialogs in
  the same style; loading, empty and error states alike.
- **D3, smoothness:** the web apps are drawn by WebView2 into a Flutter texture (webview_windows
  copies each frame), which is why scrolling is less smooth than in Edge. Try a WebView2 hosted as
  a real child window and measure both; check the drop-down problem with it. Then a profile of the
  release build for needless redraws.
- **D4, check and release:** screenshots at 100 %, 125 % and 150 % Windows scaling, light and
  dark; a few testers first, then everyone.

## Product changes, after the test

These are not part of the test. Each one is listed here and asked for before it is made.

1. **`/NOLAUNCH`** in the Excel to KML and Traverse & Level installers, so a silent update from
   the Toolkit doesn't open the program. Slope Calculator already behaves like this: it reopens
   only with `/UPDATE`. *Made in Excel to KML 4.4.3 and Traverse & Level 2.1.1; the Toolkit
   uses it from v0.6.3.*
2. **"Managed by the Toolkit"** in the three programs' own update checks, so they leave
   updating to the Toolkit when it is installed and two updaters don't offer the same update.
3. **A `latest.json` for RoadPro and Project Folder Manager**, published with each new zip.
4. **Code signing**, before a public launch, so SmartScreen and antivirus programs trust the
   Toolkit.
5. **Trials checked by the apps themselves.** A trial app opened from the Start menu isn't
   counted. An app with its own SurveyX sign-in (Terrain & Sections) could ask
   `/api/toolkit/access` at start and every minute, with the same rules. Asked of the owner; not
   made.

## Risks

| Risk | What we do |
| --- | --- |
| A program open during an update is closed by force | The Toolkit checks first and waits (T3) |
| Excel to KML and Traverse open themselves after a silent update | Automatic updates for them happen only when opened from the Toolkit, until `/NOLAUNCH` exists (T5) |
| No code signing | Every download is checked by SHA-256. Signing comes before a public launch. |
| RoadPro can't be tested in CI (no AutoCAD) | Tested by hand on a PC with AutoCAD (T9) |
| An old RoadPro in the AutoCAD Startup Suite loads as well as the new one | The Toolkit looks for it and tells the user how to remove it (T3) |
| Two updaters (the program's own and the Toolkit) | Same installer and same `latest.json`, so the result is the same. Product change 2 tidies it up. |
