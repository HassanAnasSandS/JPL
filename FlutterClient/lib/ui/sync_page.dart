import 'package:material_ui/material_ui.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import 'app.dart';

class SyncPage extends StatefulWidget {
  const SyncPage({super.key, required this.state});
  final AppState state;
  @override
  State<SyncPage> createState() => _SyncPageState();
}

class _SyncPageState extends State<SyncPage> {
  List<Json> pending = [], logs = [];
  String? error;
  @override
  void initState() {
    super.initState();
    load();
  }

  Future<void> load() async {
    final p = await widget.state.store.pending(widget.state.scope),
        l = await widget.state.store.logs(widget.state.scope);
    if (mounted) {
      setState(() {
        pending = p;
        logs = l;
      });
    }
  }

  Future<void> sync() async {
    setState(() => error = null);
    try {
      await widget.state.synchronize();
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    }
    await load();
  }

  @override
  Widget build(BuildContext context) => ListenableBuilder(
    listenable: widget.state,
    builder: (context, _) => PopScope(
      canPop: !widget.state.syncing,
      child: Scaffold(
        appBar: AppBar(title: const Text('Sync logs')),
        body: ListView(
          padding: const EdgeInsets.all(24),
          children: [
            Card(
              child: Padding(
                padding: const EdgeInsets.all(20),
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      '${pending.length} pending changes',
                      style: Theme.of(context).textTheme.headlineSmall,
                    ),
                    const SizedBox(height: 8),
                    const Text(
                      'Your league data is stored on this device. Sync uploads queued changes and downloads server updates.',
                    ),
                    const SizedBox(height: 16),
                    FilledButton.icon(
                      onPressed: widget.state.syncing ? null : sync,
                      icon: const Icon(Icons.sync),
                      label: Text(
                        widget.state.syncing
                            ? widget.state.syncProgress
                            : 'Sync now',
                      ),
                    ),
                    if (widget.state.syncing)
                      const Padding(
                        padding: EdgeInsets.only(top: 16),
                        child: LinearProgressIndicator(),
                      ),
                    if (error != null)
                      Padding(
                        padding: const EdgeInsets.only(top: 12),
                        child: Text(
                          error!,
                          style: const TextStyle(color: Colors.red),
                        ),
                      ),
                  ],
                ),
              ),
            ),
            if (pending.any((r) => r['error'] != null))
              ...pending
                  .where((r) => r['error'] != null)
                  .map(
                    (r) => Card(
                      child: ListTile(
                        leading: const Icon(
                          Icons.warning_amber,
                          color: Colors.orange,
                        ),
                        title: Text('${r['type']} · pending'),
                        subtitle: Text(r['error'].toString()),
                      ),
                    ),
                  ),
            const SizedBox(height: 16),
            const Text(
              'Recent activity',
              style: TextStyle(color: navy, fontWeight: FontWeight.bold),
            ),
            ...logs.map(
              (r) => ListTile(
                title: Text(textOf(r, 'message')),
                subtitle: Text(textOf(r, 'time')),
              ),
            ),
          ],
        ),
      ),
    ),
  );
}
