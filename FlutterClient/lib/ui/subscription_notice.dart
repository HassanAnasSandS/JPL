import 'package:material_ui/material_ui.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/app_state.dart';
import '../core/subscription.dart';

class SubscriptionNotice extends StatefulWidget {
  const SubscriptionNotice({super.key, required this.state});
  final AppState state;
  @override
  State<SubscriptionNotice> createState() => _SubscriptionNoticeState();
}

class _SubscriptionNoticeState extends State<SubscriptionNotice> {
  bool checking = false;
  String? checked;
  bool get belongsHere =>
      widget.state.session?.isHome(widget.state.leagueId) == true &&
      ['Admin', 'User'].contains(widget.state.session?.role) &&
      widget.state.session?.isGuest != true;
  Future<void> contact() async {
    final message =
        'Hello Cric360 team, I would like to renew the annual subscription for my league: ${widget.state.leagueName}. Please share payment details. Thank you.';
    await launchUrl(
      Uri.https('wa.me', '/923222857730', {'text': message}),
      mode: LaunchMode.externalApplication,
    );
  }

  Future<void> showNotice(String stamp, SubscriptionStatus status) async {
    if (checking || checked == stamp) return;
    checking = true;
    final state = widget.state, scope = widget.state.scope;
    try {
      final key = 'subscription-notice:$scope';
      if (await state.store.setting(key) == stamp) {
        checked = stamp;
        return;
      }
      if (!mounted ||
          state.session == null ||
          state.scope != scope ||
          !belongsHere) {
        return;
      }
      checked = stamp;
      await state.store.setSetting(key, stamp);
      if (!mounted) return;
      final open = await showDialog<bool>(
        context: context,
        builder: (ctx) => AlertDialog(
          title: Text(
            status.isReadOnly
                ? 'Subscription expired'
                : status.phase == 'Grace'
                ? 'Subscription payment due'
                : 'Subscription ending soon',
          ),
          content: Text(
            '${status.message}\n\nTo renew, contact Cric360 on WhatsApp 0322 2857730.',
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(ctx, false),
              child: const Text('OK'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(ctx, true),
              child: const Text('WhatsApp'),
            ),
          ],
        ),
      );
      if (open == true && mounted) await contact();
    } finally {
      checking = false;
    }
  }

  @override
  Widget build(BuildContext context) {
    final status = widget.state.subscription;
    if (!belongsHere || status == null || !status.showWarning) {
      return const SizedBox.shrink();
    }
    final stamp = '${dateText(DateTime.now())}|${status.phase}';
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (mounted) showNotice(stamp, status);
    });
    return Card(
      color: status.isReadOnly
          ? const Color(0xffffebee)
          : const Color(0xfffff3e0),
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Row(
          children: [
            const Icon(Icons.info_outline, color: Colors.brown),
            const SizedBox(width: 10),
            Expanded(
              child: Text(
                status.message,
                style: const TextStyle(color: Colors.black87),
              ),
            ),
            TextButton(onPressed: contact, child: const Text('Renew')),
          ],
        ),
      ),
    );
  }
}
