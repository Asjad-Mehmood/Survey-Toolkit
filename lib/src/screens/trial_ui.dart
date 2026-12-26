// Apps with a trial on the Toolkit's screens: opening one, and asking SurveyX for access once its
// trial is used up (lib/src/toolkit/trial.dart).
import 'package:flutter/material.dart';

import '../toolkit/feed.dart';
import '../toolkit/toolkit_model.dart';
import '../toolkit/trial.dart';
import '../ui/widgets.dart';

/// Opens [tool]; one whose trial is used up asks for access instead
Future<void> openTool(BuildContext context, ToolkitModel model, FeedTool tool) async {
  final messenger = ScaffoldMessenger.of(context);
  if (model.trialBlocks(tool)) {
    await showAskForAccess(context, model, tool);
    return;
  }
  if (model.updatesOnOpen(tool)) {
    messenger.showSnackBar(SnackBar(content: Text('Updating ${tool.name} to ${tool.version} before it opens…')));
  }
  if (!await model.open(tool)) {
    messenger.showSnackBar(SnackBar(content: Text('${tool.name} could not be opened.')));
  } else if (model.trialOf(tool) case final t? when t.stage == TrialStage.trial) {
    messenger.showSnackBar(
      SnackBar(
        content: Text('${tool.name}: ${minutesText(t.minutesLeft)} of your trial left. It counts while it\'s open.'),
      ),
    );
  }
}

/// The text of the Open button: "Ask for access" when the trial is used up
String openLabel(ToolkitModel model, FeedTool tool) => model.trialBlocks(tool) && model.account.signedIn
    ? (model.trialOf(tool)?.stage == TrialStage.locked ? 'Closed' : 'Ask for access')
    : 'Open';

Future<void> showAskForAccess(BuildContext context, ToolkitModel model, FeedTool tool) => showDialog<void>(
  context: context,
  builder: (_) => _AskDialog(model: model, tool: tool),
);

class _AskDialog extends StatefulWidget {
  const _AskDialog({required this.model, required this.tool});
  final ToolkitModel model;
  final FeedTool tool;

  @override
  State<_AskDialog> createState() => _AskDialogState();
}

class _AskDialogState extends State<_AskDialog> {
  final _text = TextEditingController();
  bool _sending = false;
  String? _problem;
  bool _sent = false;

  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  Future<void> _send() async {
    if (_text.text.trim().length < 10) {
      setState(() => _problem = 'Tell us in a sentence or two what you\'ll use it for.');
      return;
    }
    setState(() {
      _sending = true;
      _problem = null;
    });
    final problem = await widget.model.askForAccess(widget.tool, _text.text);
    if (!mounted) return;
    setState(() {
      _sending = false;
      _problem = problem;
      _sent = problem == null;
    });
  }

  static String _date(DateTime d) {
    const months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];
    final l = d.toLocal();
    return '${l.day} ${months[l.month - 1]} ${l.year}';
  }

  @override
  Widget build(BuildContext context) {
    final tool = widget.tool;
    final model = widget.model;
    final t = model.trialOf(tool);
    final close = TextButton(onPressed: () => Navigator.pop(context), child: const Text('Close'));

    if (!model.account.signedIn) {
      return AlertDialog(
        title: Text('Sign in to use ${tool.name}'),
        content: const Text('Its trial is kept with your SurveyX account. Sign in to the Toolkit, then open it again.'),
        actions: [close],
      );
    }
    if (t?.stage == TrialStage.locked) {
      return AlertDialog(
        title: Text('${tool.name} is closed for this account'),
        content: Text(
          [
            'SurveyX has closed ${tool.name} for your account. Write to us from Help if you think this is a mistake.',
            if (t?.note != null) 'Our note: ${t!.note}',
          ].join('\n\n'),
        ),
        actions: [close],
      );
    }
    if (_sent || (t?.pending ?? false)) {
      return AlertDialog(
        title: const Text('Your request is with us'),
        content: Text(
          'We\'ll email you when SurveyX has answered. Once you have access, ${tool.name} opens from here as before.',
        ),
        actions: [close],
      );
    }
    final now = DateTime.now();
    if (t != null && !t.canAsk(now) && t.askAgainAt != null) {
      return AlertDialog(
        title: Text('Your request for ${tool.name} was declined'),
        content: Text(
          [if (t.note != null) 'Our note: ${t.note}', 'You can ask again from ${_date(t.askAgainAt!)}.'].join('\n\n'),
        ),
        actions: [close],
      );
    }
    return AlertDialog(
      title: Text('Your trial of ${tool.name} is used up'),
      content: SizedBox(
        width: 460,
        child: Column(
          mainAxisSize: MainAxisSize.min,
          crossAxisAlignment: CrossAxisAlignment.stretch,
          children: [
            Text(
              t == null
                  ? 'Ask SurveyX for access to keep using it.'
                  : 'You used ${minutesText(t.usedMinutes)} of ${minutesText(t.minutes)}. Ask SurveyX for access to keep using it: we usually answer within a day, by email.',
            ),
            if (t?.request == 'declined' && t?.note != null) ...[
              const SizedBox(height: 10),
              Text('Our last note: ${t!.note}'),
            ],
            const SizedBox(height: 14),
            TextField(
              controller: _text,
              minLines: 3,
              maxLines: 6,
              maxLength: 1000,
              enabled: !_sending,
              decoration: const InputDecoration(
                labelText: 'What will you use it for?',
                hintText: 'For example: road sections for a 3-week project at work',
                border: OutlineInputBorder(),
              ),
            ),
            if (_problem != null) Notice(_problem!, kind: NoticeKind.problem),
          ],
        ),
      ),
      actions: [
        TextButton(onPressed: _sending ? null : () => Navigator.pop(context), child: const Text('Not now')),
        FilledButton(onPressed: _sending ? null : _send, child: Text(_sending ? 'Sending…' : 'Ask for access')),
      ],
    );
  }
}
