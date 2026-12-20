import 'package:material_ui/material_ui.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/subscription.dart';
import 'app.dart';

/// Records fees received outside the app; never charges a bank/card account.
class SubscriptionPage extends StatefulWidget {
  const SubscriptionPage({
    super.key,
    required this.state,
    required this.league,
  });
  final AppState state;
  final Json league;
  @override
  State<SubscriptionPage> createState() => _SubscriptionPageState();
}

class _SubscriptionPageState extends State<SubscriptionPage> {
  Json? detail;
  String? error;
  bool busy = false;
  String get endpoint => 'api/leagues/${widget.league['id']}/subscription';
  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load({
    String? action,
    Json? body,
    String method = 'POST',
  }) async {
    if (busy) return;
    setState(() {
      busy = true;
      error = null;
    });
    try {
      if (widget.state.session?.isPlatform != true) {
        throw const ApiFailure(
          'Only the platform admin can manage subscriptions.',
        );
      }
      final result = object(
        await widget.state.api.request(
          action == null ? endpoint : '$endpoint/$action',
          method: action == null ? 'GET' : method,
          body: body,
        ),
      );
      if (mounted) setState(() => detail = result);
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> addPayment() async {
    final payment = await showDialog<Json>(
      context: context,
      builder: (_) => const PaymentDialog(),
    );
    if (payment != null) await load(action: 'payments', body: payment);
  }

  Future<void> voidPayment(Json payment) async {
    var enteredReason = '';
    final form = GlobalKey<FormState>();
    final reason = await showDialog<String>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Void payment'),
        content: Form(
          key: form,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              Text(
                'Cancel ${payment['amount']} ${payment['currency']} received on ${payment['paidOn']}? The payment remains in history.',
              ),
              const SizedBox(height: 16),
              TextFormField(
                onChanged: (v) => enteredReason = v,
                maxLength: 300,
                decoration: const InputDecoration(labelText: 'Reason'),
                validator: (v) =>
                    v == null || v.trim().isEmpty ? 'Enter a reason.' : null,
              ),
            ],
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () {
              if (form.currentState!.validate()) {
                Navigator.pop(ctx, enteredReason.trim());
              }
            },
            child: const Text('Void payment'),
          ),
        ],
      ),
    );
    if (reason != null) {
      await load(
        action: 'payments/${payment['id']}/void',
        body: {'reason': reason},
      );
    }
  }

  Future<void> trial() async {
    final current =
        calendarDate(object(detail!['status'])['trialEndsOn']) ??
        DateTime.now();
    final selected = await showDatePicker(
      context: context,
      initialDate: current,
      firstDate: DateTime(2000),
      lastDate: DateTime(2100),
    );
    if (selected == null || !mounted) return;
    final confirmed = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Change trial end?'),
        content: Text(
          'Set the free trial end to ${dateText(selected)}? This can change whether the league is writable.',
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('Save'),
          ),
        ],
      ),
    );
    if (confirmed == true) {
      await load(
        action: 'trial',
        method: 'PUT',
        body: {'trialEndsOn': dateText(selected)},
      );
    }
  }

  @override
  Widget build(BuildContext context) {
    final status = detail?['status'] is Map
        ? object(detail!['status'])
        : <String, dynamic>{};
    final payments = objects(detail?['payments']);
    return Scaffold(
      appBar: AppBar(
        title: Text(
          '${textOf(widget.league, 'name', 'League')} · Subscription',
        ),
        actions: [
          IconButton(
            onPressed: busy ? null : load,
            icon: const Icon(Icons.refresh),
            tooltip: 'Refresh',
          ),
        ],
      ),
      body: detail == null
          ? busy
                ? const Center(child: CircularProgressIndicator())
                : ErrorPanel(
                    message: error ?? 'Unable to load subscription.',
                    retry: load,
                  )
          : ListView(
              padding: const EdgeInsets.all(20),
              children: [
                if (busy) const LinearProgressIndicator(),
                if (error != null)
                  Padding(
                    padding: const EdgeInsets.all(12),
                    child: Text(
                      error!,
                      style: const TextStyle(color: Colors.red),
                    ),
                  ),
                Card(
                  child: Padding(
                    padding: const EdgeInsets.all(20),
                    child: Column(
                      crossAxisAlignment: CrossAxisAlignment.start,
                      children: [
                        Text(
                          textOf(status, 'phase'),
                          style: Theme.of(context).textTheme.headlineSmall,
                        ),
                        const SizedBox(height: 8),
                        Text(textOf(status, 'message')),
                        const SizedBox(height: 12),
                        Text(
                          'Trial end: ${status['trialEndsOn']}\nPaid through: ${status['paidThrough'] ?? 'No payment yet'}\nGrace ends: ${status['graceEndsOn']}',
                        ),
                        const SizedBox(height: 20),
                        Wrap(
                          spacing: 12,
                          runSpacing: 12,
                          children: [
                            FilledButton.icon(
                              onPressed: busy ? null : addPayment,
                              icon: const Icon(Icons.receipt_long),
                              label: const Text('Record payment'),
                            ),
                            OutlinedButton(
                              onPressed: busy ? null : trial,
                              child: const Text('Change trial end'),
                            ),
                          ],
                        ),
                      ],
                    ),
                  ),
                ),
                const SizedBox(height: 20),
                Text(
                  'Payment history',
                  style: Theme.of(context).textTheme.titleLarge,
                ),
                if (payments.isEmpty)
                  const Padding(
                    padding: EdgeInsets.all(20),
                    child: Text('No payments recorded.'),
                  ),
                ...payments.map(
                  (p) => Card(
                    child: Padding(
                      padding: const EdgeInsets.all(16),
                      child: Column(
                        crossAxisAlignment: CrossAxisAlignment.start,
                        children: [
                          Text(
                            '${p['amount']} ${p['currency']} · ${p['method']}',
                            style: const TextStyle(fontWeight: FontWeight.bold),
                          ),
                          Text(
                            'Paid ${p['paidOn']} · ${p['years']} year(s)\nCovers ${p['periodStart']} to ${p['periodEnd']}',
                          ),
                          if (textOf(p, 'reference').isNotEmpty)
                            Text('Reference: ${p['reference']}'),
                          if (textOf(p, 'notes').isNotEmpty)
                            Text(textOf(p, 'notes')),
                          if (p['isVoided'] == true)
                            Text(
                              'Voided: ${p['voidReason']}',
                              style: const TextStyle(color: Colors.red),
                            )
                          else
                            TextButton(
                              onPressed: busy ? null : () => voidPayment(p),
                              child: const Text('Void payment'),
                            ),
                        ],
                      ),
                    ),
                  ),
                ),
              ],
            ),
    );
  }
}

class PaymentDialog extends StatefulWidget {
  const PaymentDialog({super.key});
  @override
  State<PaymentDialog> createState() => _PaymentDialogState();
}

class _PaymentDialogState extends State<PaymentDialog> {
  final form = GlobalKey<FormState>();
  final amount = TextEditingController(),
      reference = TextEditingController(),
      notes = TextEditingController();
  DateTime paidOn = DateTime.now();
  String method = 'Cash';
  int years = 1;
  @override
  void dispose() {
    amount.dispose();
    reference.dispose();
    notes.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) => AlertDialog(
    title: const Text('Record received payment'),
    content: SizedBox(
      width: 440,
      child: SingleChildScrollView(
        child: Form(
          key: form,
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              const Text(
                'Record an annual fee already received outside the app. Currency: PKR.',
              ),
              const SizedBox(height: 16),
              TextFormField(
                controller: amount,
                keyboardType: const TextInputType.numberWithOptions(
                  decimal: true,
                ),
                decoration: const InputDecoration(
                  labelText: 'Amount received (PKR)',
                ),
                validator: (v) {
                  final n = double.tryParse(v ?? '');
                  return n == null || !n.isFinite || n <= 0 || n > 100000000
                      ? 'Enter an amount from 0.01 to 100,000,000.'
                      : null;
                },
              ),
              const SizedBox(height: 12),
              DropdownButtonFormField<String>(
                initialValue: method,
                decoration: const InputDecoration(labelText: 'Payment method'),
                items:
                    [
                          'Cash',
                          'Bank transfer',
                          'JazzCash',
                          'Easypaisa',
                          'Cheque',
                          'Other',
                        ]
                        .map((v) => DropdownMenuItem(value: v, child: Text(v)))
                        .toList(),
                onChanged: (v) => method = v!,
              ),
              const SizedBox(height: 12),
              DropdownButtonFormField<int>(
                initialValue: years,
                decoration: const InputDecoration(labelText: 'Years'),
                items: List.generate(
                  5,
                  (i) =>
                      DropdownMenuItem(value: i + 1, child: Text('${i + 1}')),
                ),
                onChanged: (v) => years = v!,
              ),
              ListTile(
                contentPadding: EdgeInsets.zero,
                title: const Text('Paid on'),
                subtitle: Text(dateText(paidOn)),
                trailing: const Icon(Icons.calendar_month),
                onTap: () async {
                  final now = DateTime.now();
                  final date = await showDatePicker(
                    context: context,
                    initialDate: paidOn,
                    firstDate: DateTime(now.year - 2, now.month, now.day),
                    lastDate: now,
                  );
                  if (date != null && mounted) setState(() => paidOn = date);
                },
              ),
              TextFormField(
                controller: reference,
                maxLength: 100,
                decoration: const InputDecoration(
                  labelText: 'Reference (optional)',
                ),
              ),
              TextFormField(
                controller: notes,
                maxLength: 500,
                maxLines: 3,
                decoration: const InputDecoration(
                  labelText: 'Notes (optional)',
                ),
              ),
            ],
          ),
        ),
      ),
    ),
    actions: [
      TextButton(
        onPressed: () => Navigator.pop(context),
        child: const Text('Cancel'),
      ),
      FilledButton(
        onPressed: () {
          if (form.currentState!.validate()) {
            Navigator.pop(context, <String, dynamic>{
              'amount': double.parse(amount.text),
              'paidOn': dateText(paidOn),
              'method': method,
              'years': years,
              'reference': reference.text.trim(),
              'notes': notes.text.trim(),
            });
          }
        },
        child: const Text('Record payment'),
      ),
    ],
  );
}
