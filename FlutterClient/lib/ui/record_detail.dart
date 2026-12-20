import 'dart:async';

import 'package:material_ui/material_ui.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/scoring.dart';
import '../core/auction_notes.dart';
import 'app.dart';
import 'catalog.dart';
import 'editor.dart';
import 'scoring_page.dart';
import 'subscription_page.dart';

class RecordDetail extends StatefulWidget {
  const RecordDetail({
    super.key,
    required this.state,
    required this.module,
    required this.row,
  });
  final AppState state;
  final Module module;
  final Json row;
  @override
  State<RecordDetail> createState() => _RecordDetailState();
}

class _RecordDetailState extends State<RecordDetail>
    with WidgetsBindingObserver {
  Json? data;
  String? error;
  bool loading = true, refreshing = false, active = true;
  Timer? timer;
  bool get isEvent => ['Tournament', 'Series'].contains(widget.module.type);
  String get id => textOf(widget.row, 'id', textOf(widget.row, 'playerId'));
  bool get canEdit =>
      widget.module.editable &&
      (widget.state.canWrite || widget.state.session!.isPlatform);
  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    load();
    if (!widget.state.local &&
        ['Match', 'NetSession'].contains(widget.module.type)) {
      timer = Timer.periodic(const Duration(seconds: 15), (_) {
        if (active && !refreshing && number(data ?? {}, 'status') == 1) {
          load(quiet: true);
        }
      });
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    active = state == AppLifecycleState.resumed;
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    timer?.cancel();
    super.dispose();
  }

  Future<void> load({bool quiet = false}) async {
    if (refreshing) return;
    refreshing = true;
    if (!quiet) {
      setState(() {
        loading = true;
        error = null;
      });
    }
    try {
      Json result;
      if (widget.state.local) {
        result = await widget.state.detail(
          widget.module.endpoint,
          widget.module.type,
          id,
        );
        if (result.isEmpty) result = widget.row;
        if (['Match', 'NetSession'].contains(widget.module.type)) {
          result = await localScorecard(result);
        }
      } else if ([
        'Statistics',
        'Rankings',
        'HallOfFame',
        'Strength',
      ].contains(widget.module.type)) {
        result = widget.row;
      } else {
        result = object(
          await widget.state.api.request(
            '${widget.module.endpoint}/$id${widget.module.detailSuffix}',
          ),
        );
      }
      if (mounted) {
        setState(() {
          data = result;
          error = null;
        });
      }
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      refreshing = false;
      if (mounted) setState(() => loading = false);
    }
  }

  Future<Json> localScorecard(Json parent) async {
    final scope = widget.state.scope, store = widget.state.store;
    final players = await store.all(scope, 'Player'),
        teams = await store.all(scope, 'Team');
    final names = {
      for (final p in players) textOf(p, 'id'): textOf(p, 'fullName'),
    };
    final teamNames = {
      for (final t in teams) textOf(t, 'id'): textOf(t, 'name'),
    };
    if (widget.module.type == 'NetSession') {
      final balls = (await store.related(scope, 'NetDelivery', 'sessionId', id))
        ..sort(
          (a, b) => number(a, 'sequence').compareTo(number(b, 'sequence')),
        );
      final total = InningsTotal.from(balls);
      return {
        ...parent,
        'runs': total.runs,
        'wickets': total.wickets,
        'overs': total.overs,
        'batting': battingRows(balls, names),
        'bowling': bowlingRows(balls, names),
      };
    }
    final innings = (await store.related(scope, 'Innings', 'matchId', id))
      ..sort(
        (a, b) =>
            number(a, 'inningsNumber').compareTo(number(b, 'inningsNumber')),
      );
    final balls = (await store.related(scope, 'Delivery', 'matchId', id))
      ..sort((a, b) => number(a, 'sequence').compareTo(number(b, 'sequence')));
    return {
      ...parent,
      'teamAName': teamNames[parent['teamAId']] ?? 'Team A',
      'teamBName': teamNames[parent['teamBId']] ?? 'Team B',
      'innings': innings.map((i) {
        final deliveries = balls
            .where((b) => b['inningsId'] == i['id'])
            .toList();
        final total = InningsTotal.from(deliveries);
        return {
          ...i,
          'teamName':
              teamNames[i['battingTeamId']] ?? 'Innings ${i['inningsNumber']}',
          'runs': total.runs,
          'wickets': total.wickets,
          'overs': total.overs,
          'runRate': total.runRate.toStringAsFixed(2),
          'batting': battingRows(deliveries, names),
          'bowling': bowlingRows(deliveries, names),
        };
      }).toList(),
    };
  }

  Widget eventFixtures() {
    final fixtures = objects(data!['fixtures'])
      ..sort((a, b) => number(a, 'sequence').compareTo(number(b, 'sequence')));
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (widget.state.canWrite && number(data!, 'status') == 0)
          FilledButton.icon(
            onPressed: () async {
              try {
                await widget.state.generateFixtures(widget.module.type, id);
                await load();
              } catch (e) {
                if (mounted) setState(() => error = e.toString());
              }
            },
            icon: const Icon(Icons.calendar_month),
            label: const Text('Generate fixtures'),
          ),
        ...fixtures.map(
          (f) => Card(
            child: ListTile(
              title: Text(textOf(f, 'label', 'Match ${f['sequence']}')),
              subtitle: Text(
                '${textOf(f, 'teamAName', textOf(f, 'teamASlot', 'Team A'))} vs ${textOf(f, 'teamBName', textOf(f, 'teamBSlot', 'Team B'))}',
              ),
              trailing: Icon(
                f['matchId'] != null
                    ? Icons.scoreboard_outlined
                    : Icons.play_circle_outline,
              ),
              onTap: f['matchId'] == null && !widget.state.canWrite
                  ? null
                  : () async {
                      try {
                        final match = widget.state.local
                            ? await widget.state.createFixtureMatch(
                                widget.module.type,
                                id,
                                f,
                              )
                            : <String, dynamic>{
                                'id': f['matchId'],
                                'title': f['label'],
                              };
                        if (!mounted) return;
                        await Navigator.of(context).push(
                          MaterialPageRoute(
                            builder: (_) => RecordDetail(
                              state: widget.state,
                              module: modules.firstWhere(
                                (m) => m.type == 'Match',
                              ),
                              row: match,
                            ),
                          ),
                        );
                        await load();
                      } catch (e) {
                        if (mounted) setState(() => error = e.toString());
                      }
                    },
            ),
          ),
        ),
        const SizedBox(height: 16),
      ],
    );
  }

  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(
      title: Text(titleFor(widget.row)),
      actions: [
        IconButton(
          tooltip: 'Refresh',
          onPressed: load,
          icon: const Icon(Icons.refresh),
        ),
        if (canEdit)
          IconButton(
            tooltip: 'Edit',
            onPressed: () async {
              final changed = await Navigator.push<bool>(
                context,
                MaterialPageRoute(
                  builder: (_) => RecordEditor(
                    state: widget.state,
                    module: widget.module,
                    record: widget.row,
                  ),
                ),
              );
              if (changed == true) load();
            },
            icon: const Icon(Icons.edit_outlined),
          ),
      ],
    ),
    body: loading
        ? const Center(child: CircularProgressIndicator())
        : data == null
        ? ErrorPanel(
            message: error ?? 'Unable to load this record.',
            retry: load,
          )
        : ListView(
            padding: const EdgeInsets.all(20),
            children: [
              if (error != null)
                Text(error!, style: const TextStyle(color: Colors.red)),
              if (widget.state.canWrite &&
                  ['Match', 'NetSession'].contains(widget.module.type) &&
                  number(data!, 'status') < 2)
                Padding(
                  padding: const EdgeInsets.only(bottom: 16),
                  child: FilledButton.icon(
                    onPressed: () async {
                      await Navigator.of(context).push(
                        MaterialPageRoute(
                          builder: (_) => ScoringPage(
                            state: widget.state,
                            module: widget.module,
                            record: widget.row,
                          ),
                        ),
                      );
                      load();
                    },
                    icon: const Icon(Icons.sports_cricket),
                    label: const Text('Open scoring'),
                  ),
                ),
              if (textOf(data!, 'liveStreamUrl').isNotEmpty)
                OutlinedButton.icon(
                  onPressed: () async {
                    final uri = Uri.tryParse(textOf(data!, 'liveStreamUrl'));
                    if (uri != null && uri.scheme == 'https') {
                      await launchUrl(
                        uri,
                        mode: LaunchMode.externalApplication,
                      );
                    }
                  },
                  icon: const Icon(Icons.play_circle_outline),
                  label: const Text('Watch live stream'),
                ),
              if (isEvent) eventFixtures(),
              if (widget.module.type == 'Auction') ...[
                if (AuctionNotes(textOf(data!, 'notes')).manuallyCompleted)
                  const Padding(
                    padding: EdgeInsets.all(12),
                    child: Text(
                      'Completed',
                      style: TextStyle(fontWeight: FontWeight.bold),
                    ),
                  )
                else if (widget.state.canWrite &&
                    AuctionNotes(textOf(data!, 'notes'))
                        .ownedBy(widget.state.session!.userId))
                  OutlinedButton.icon(
                    onPressed: () async {
                      final yes = await showDialog<bool>(
                        context: context,
                        builder: (ctx) => AlertDialog(
                          title: const Text('Mark auction complete?'),
                          content: const Text(
                            'Unpicked players stay unsold. Any open bidding round is closed. The completed auction cannot be deleted.',
                          ),
                          actions: [
                            TextButton(
                              onPressed: () => Navigator.pop(ctx, false),
                              child: const Text('Cancel'),
                            ),
                            FilledButton(
                              onPressed: () => Navigator.pop(ctx, true),
                              child: const Text('Complete'),
                            ),
                          ],
                        ),
                      );
                      if (yes == true) {
                        try {
                          await widget.state.completeAuction(id);
                          await load();
                        } catch (e) {
                          if (mounted) setState(() => error = e.toString());
                        }
                      }
                    },
                    icon: const Icon(Icons.check_circle_outline),
                    label: const Text('Mark complete'),
                  ),
              ],
              if (widget.module.type == 'League' &&
                  widget.state.session?.isPlatform == true)
                Padding(
                  padding: const EdgeInsets.only(bottom: 16),
                  child: FilledButton.icon(
                    onPressed: () async {
                      await Navigator.of(context).push(
                        MaterialPageRoute(
                          builder: (_) => SubscriptionPage(
                            state: widget.state,
                            league: {...widget.row, ...?data},
                          ),
                        ),
                      );
                      if (mounted) await load();
                    },
                    icon: const Icon(Icons.receipt_long),
                    label: const Text('Subscription & payments'),
                  ),
                ),
              DataSections(
                data: {
                  for (final e in data!.entries)
                    if (!isEvent || e.key != 'fixtures') e.key: e.value,
                },
              ),
              if (canEdit)
                Padding(
                  padding: const EdgeInsets.only(top: 24),
                  child: OutlinedButton.icon(
                    style: OutlinedButton.styleFrom(
                      foregroundColor: Colors.red,
                    ),
                    onPressed: () async {
                      final yes = await showDialog<bool>(
                        context: context,
                        builder: (context) => AlertDialog(
                          title: const Text('Delete record?'),
                          content: const Text(
                            'This will remove the record. Continue?',
                          ),
                          actions: [
                            TextButton(
                              onPressed: () => Navigator.pop(context, false),
                              child: const Text('Cancel'),
                            ),
                            FilledButton(
                              onPressed: () => Navigator.pop(context, true),
                              child: const Text('Delete'),
                            ),
                          ],
                        ),
                      );
                      if (yes == true) {
                        try {
                          final row = widget.state.local
                              ? await widget.state.store.get(
                                      widget.state.scope,
                                      widget.module.type,
                                      id,
                                    ) ??
                                    widget.row
                              : widget.row;
                          await widget.state.remove(
                            widget.module.endpoint,
                            widget.module.type,
                            row,
                          );
                          if (context.mounted) Navigator.pop(context);
                        } catch (e) {
                          if (mounted) setState(() => error = e.toString());
                        }
                      }
                    },
                    icon: const Icon(Icons.delete_outline),
                    label: const Text('Delete'),
                  ),
                ),
            ],
          ),
  );
}

bool displayField(String key) =>
    !key.toLowerCase().endsWith('id') &&
    !key.toLowerCase().endsWith('ids') &&
    !key.toLowerCase().endsWith('json') &&
    ![
      'version',
      'isDeleted',
      'token',
      'password',
      'imageBase64',
      'createdAtUtc',
      'updatedAtUtc',
      'startedAtUtc',
      'isLegalDelivery',
    ].contains(key);

class DataSections extends StatelessWidget {
  const DataSections({super.key, required this.data});
  final Json data;
  @override
  Widget build(BuildContext context) {
    final scalar = data.entries
        .where(
          (e) =>
              displayField(e.key) &&
              e.value != null &&
              e.value is! Map &&
              e.value is! List &&
              e.value.toString().isNotEmpty,
        )
        .toList();
    final nested = data.entries
        .where(
          (e) => displayField(e.key) && (e.value is Map || e.value is List),
        )
        .toList();
    return Column(
      crossAxisAlignment: CrossAxisAlignment.stretch,
      children: [
        if (scalar.isNotEmpty)
          Card(
            child: Padding(
              padding: const EdgeInsets.all(16),
              child: Wrap(
                spacing: 24,
                runSpacing: 18,
                children: scalar
                    .map(
                      (e) => SizedBox(
                        width: 220,
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              humanize(e.key),
                              style: const TextStyle(
                                color: Colors.blueGrey,
                                fontSize: 12,
                              ),
                            ),
                            const SizedBox(height: 4),
                            SelectableText(
                              e.value is bool
                                  ? (e.value == true ? 'Yes' : 'No')
                                  : e.value.toString(),
                              style: const TextStyle(
                                fontSize: 16,
                                fontWeight: FontWeight.w600,
                              ),
                            ),
                          ],
                        ),
                      ),
                    )
                    .toList(),
              ),
            ),
          ),
        ...nested.map(
          (e) => Padding(
            padding: const EdgeInsets.only(top: 16),
            child: Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                Text(
                  humanize(e.key),
                  style: Theme.of(context).textTheme.titleLarge,
                ),
                const SizedBox(height: 8),
                if (e.value is Map)
                  DataSections(data: object(e.value))
                else if ((e.value as List).isEmpty)
                  const Text('No records.')
                else if ((e.value as List).every((v) => v is Map))
                  ...objects(e.value).map((row) => DataSections(data: row))
                else
                  Text((e.value as List).join(' · ')),
              ],
            ),
          ),
        ),
      ],
    );
  }
}
