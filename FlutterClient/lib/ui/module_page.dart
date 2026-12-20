import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';

import 'package:material_ui/material_ui.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/strength.dart';
import 'app.dart';
import 'catalog.dart';
import 'editor.dart';
import 'record_detail.dart';

class ModulePage extends StatefulWidget {
  const ModulePage({
    super.key,
    required this.state,
    required this.module,
    this.active = true,
  });
  final AppState state;
  final Module module;
  final bool active;
  @override
  State<ModulePage> createState() => _ModulePageState();
}

class _ModulePageState extends State<ModulePage> with WidgetsBindingObserver {
  final search = TextEditingController(), scroll = ScrollController();
  Timer? debounce;
  List<Json> items = [];
  List<Json>? strengthBoard;
  int total = 0, generation = 0;
  bool busy = false;
  String? error;
  String category = '', endpoint = '';
  int loadedVersion = -1;
  DateTime? loadedAt;
  bool get stale =>
      loadedVersion != widget.state.dataVersion ||
      loadedAt == null ||
      DateTime.now().difference(loadedAt!) >=
          Duration(minutes: widget.state.local ? 15 : 2);
  @override
  void didUpdateWidget(ModulePage oldWidget) {
    super.didUpdateWidget(oldWidget);
    if (widget.active &&
        stale &&
        !busy &&
        ModalRoute.of(context)?.isCurrent == true) {
      load(reset: true);
    }
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed && widget.active && stale) {
      load(reset: true);
    }
  }

  bool get canEdit =>
      widget.module.editable &&
      (widget.state.canWrite || widget.state.session!.isPlatform);
  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    endpoint = widget.module.endpoint;
    scroll.addListener(() {
      if (scroll.position.extentAfter < 400 && !busy && items.length < total) {
        load();
      }
    });
    load(reset: true);
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    debounce?.cancel();
    search.dispose();
    scroll.dispose();
    super.dispose();
  }

  Future<void> load({bool reset = false}) async {
    if (busy && !reset) return;
    final request = reset ? ++generation : generation;
    final version = widget.state.dataVersion;
    if (reset) strengthBoard = null;
    if (reset) items = [];
    setState(() {
      busy = true;
      error = null;
    });
    try {
      final PageResult result;
      if (widget.module.type == 'Strength') {
        if (strengthBoard == null) {
          dynamic board;
          if (widget.state.local) {
            final cached = await widget.state.store.setting(
              'report:${widget.state.scope}:api/stats/leaderboard',
            );
            if (cached == null) {
              throw const ApiFailure('Run Sync to download league statistics.');
            }
            board = jsonDecode(cached);
          } else {
            board = await widget.state.api.request('api/stats/leaderboard');
          }
          strengthBoard = await compute(strengthScores, objects(board));
        }
        final filtered = strengthBoard!
            .where(
              (r) => textOf(
                r,
                'playerName',
              ).toLowerCase().contains(search.text.trim().toLowerCase()),
            )
            .toList();
        result = PageResult(
          filtered.skip(items.length).take(30).toList(),
          filtered.length,
        );
      } else {
        result = await widget.state.page(
          endpoint,
          widget.module.type,
          skip: items.length,
          q: search.text.trim(),
          filters: {if (category.isNotEmpty) 'category': category},
        );
      }
      if (mounted && request == generation) {
        setState(() {
          items.addAll(result.items);
          total = result.total;
          loadedVersion = version;
          loadedAt = DateTime.now();
        });
      }
    } catch (e) {
      if (mounted && request == generation) {
        setState(() => error = e.toString());
      }
    } finally {
      if (mounted && request == generation) setState(() => busy = false);
    }
  }

  Future<void> edit([Json? row]) async {
    final changed = await Navigator.of(context).push<bool>(
      MaterialPageRoute(
        builder: (_) => RecordEditor(
          state: widget.state,
          module: widget.module,
          record: row,
        ),
      ),
    );
    if (changed == true && mounted) load(reset: true);
  }

  Map<String, String> get categories => switch (widget.module.type) {
    'Rankings' => {
      'batting': 'Batting',
      'bowling': 'Bowling',
      'allrounder': 'All-rounder',
      'fielder': 'Fielder',
      'captain': 'Captain',
      'team': 'Teams',
    },
    'HallOfFame' => {
      'pom': 'Player of the Match',
      'captain': 'Captain trophies',
      'tourchamp': 'Tournament champions',
      'serieschamp': 'Series champions',
      'potour': 'Player of the Tournament',
      'poseries': 'Player of the Series',
      'bestbat': 'Best batsman',
      'bestbowl': 'Best bowler',
      'bestfield': 'Best fielder',
    },
    _ => {},
  };
  @override
  Widget build(BuildContext context) => Column(
    children: [
      Padding(
        padding: const EdgeInsets.fromLTRB(20, 20, 20, 8),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Expanded(
                  child: TextField(
                    controller: search,
                    decoration: InputDecoration(
                      hintText: 'Search ${widget.module.title.toLowerCase()}',
                      prefixIcon: const Icon(Icons.search),
                      suffixIcon: search.text.isNotEmpty
                          ? IconButton(
                              tooltip: 'Clear search',
                              onPressed: () {
                                search.clear();
                                load(reset: true);
                              },
                              icon: const Icon(Icons.close),
                            )
                          : null,
                    ),
                    onChanged: (_) {
                      debounce?.cancel();
                      debounce = Timer(
                        const Duration(milliseconds: 300),
                        () => load(reset: true),
                      );
                    },
                  ),
                ),
                const SizedBox(width: 8),
                IconButton(
                  tooltip: 'Refresh',
                  onPressed: () => load(reset: true),
                  icon: const Icon(Icons.refresh),
                ),
                if (canEdit)
                  FilledButton.icon(
                    onPressed: () => edit(),
                    icon: const Icon(Icons.add),
                    label: const Text('Add'),
                  ),
              ],
            ),
            if (categories.isNotEmpty || widget.module.tabs.isNotEmpty)
              SingleChildScrollView(
                scrollDirection: Axis.horizontal,
                child: Padding(
                  padding: const EdgeInsets.symmetric(vertical: 12),
                  child: Row(
                    children: [
                      ...categories.entries.map(
                        (e) => Padding(
                          padding: const EdgeInsets.only(right: 8),
                          child: ChoiceChip(
                            label: Text(e.value),
                            selected:
                                (category.isEmpty
                                    ? categories.keys.first
                                    : category) ==
                                e.key,
                            onSelected: (_) {
                              category = e.key;
                              load(reset: true);
                            },
                          ),
                        ),
                      ),
                      ...widget.module.tabs.entries.map(
                        (e) => Padding(
                          padding: const EdgeInsets.only(right: 8),
                          child: ChoiceChip(
                            label: Text(e.key),
                            selected: endpoint == e.value,
                            onSelected: (_) {
                              endpoint = e.value;
                              load(reset: true);
                            },
                          ),
                        ),
                      ),
                    ],
                  ),
                ),
              ),
            const SizedBox(height: 8),
            Text(
              '$total records${widget.state.local ? ' · On this device' : ''}',
              style: Theme.of(context).textTheme.bodySmall,
            ),
          ],
        ),
      ),
      if (busy) const LinearProgressIndicator(minHeight: 2),
      Expanded(
        child: error != null && items.isEmpty
            ? ErrorPanel(message: error!, retry: () => load(reset: true))
            : !busy && items.isEmpty
            ? Center(
                child: Padding(
                  padding: const EdgeInsets.all(24),
                  child: Column(
                    mainAxisSize: MainAxisSize.min,
                    children: [
                      Icon(
                        widget.module.icon,
                        size: 56,
                        color: Colors.blueGrey,
                      ),
                      const SizedBox(height: 16),
                      Text(
                        search.text.isEmpty
                            ? 'No ${widget.module.title.toLowerCase()} yet.'
                            : 'No matching records.',
                      ),
                      if (widget.state.local)
                        const Padding(
                          padding: EdgeInsets.only(top: 8),
                          child: Text(
                            'Use Sync logs to download existing league data.',
                            textAlign: TextAlign.center,
                          ),
                        ),
                    ],
                  ),
                ),
              )
            : RefreshIndicator(
                onRefresh: () => load(reset: true),
                child: ListView.builder(
                  controller: scroll,
                  padding: const EdgeInsets.fromLTRB(20, 4, 20, 24),
                  itemCount: items.length + (error != null ? 1 : 0),
                  itemBuilder: (context, index) {
                    if (index == items.length) {
                      return TextButton(
                        onPressed: load,
                        child: Text('$error · Retry'),
                      );
                    }
                    final row = items[index];
                    return RecordCard(
                      row: row,
                      module: widget.module,
                      onTap: () async {
                        await Navigator.of(context).push(
                          MaterialPageRoute(
                            builder: (_) => RecordDetail(
                              state: widget.state,
                              module: widget.module,
                              row: row,
                            ),
                          ),
                        );
                        if (mounted && stale) load(reset: true);
                      },
                      onEdit: canEdit ? () => edit(row) : null,
                    );
                  },
                ),
              ),
      ),
    ],
  );
}

class RecordCard extends StatelessWidget {
  const RecordCard({
    super.key,
    required this.row,
    required this.module,
    required this.onTap,
    this.onEdit,
  });
  final Json row;
  final Module module;
  final VoidCallback onTap;
  final VoidCallback? onEdit;
  @override
  Widget build(BuildContext context) {
    final isMatch = module.type == 'Match';
    final details = <String>[];
    for (final key in [
      'detailsLine',
      'resultText',
      'metaLine',
      'playingRole',
      'captainName',
      'detail',
      'venue',
      'role',
      'leagueName',
    ]) {
      if (textOf(row, key).isNotEmpty) details.add(textOf(row, key));
    }
    for (final key in [
      'runs',
      'wickets',
      'points',
      'rating',
      'trophies',
      'matches',
      'playerCount',
      'bookingCost',
      'amount',
    ]) {
      if (row[key] != null) details.add('${humanize(key)}: ${row[key]}');
    }
    return Card(
      clipBehavior: Clip.antiAlias,
      child: InkWell(
        onTap: onTap,
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              CircleAvatar(
                backgroundColor: navy,
                foregroundColor: lime,
                child: row['rank'] != null
                    ? Text('${row['rank']}')
                    : Icon(module.icon),
              ),
              const SizedBox(width: 14),
              Expanded(
                child: Column(
                  crossAxisAlignment: CrossAxisAlignment.start,
                  children: [
                    Text(
                      titleFor(row),
                      style: const TextStyle(
                        fontSize: 16,
                        fontWeight: FontWeight.bold,
                        color: navy,
                      ),
                    ),
                    if (isMatch && row['teamAName'] != null) ...[
                      const SizedBox(height: 12),
                      Text(
                        '${row['teamAName']}   ${number(row, 'teamARuns')}/${number(row, 'teamAWickets')}',
                        style: const TextStyle(
                          fontSize: 18,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                      Text(
                        '${row['teamBName']}   ${number(row, 'teamBRuns')}/${number(row, 'teamBWickets')}',
                        style: const TextStyle(
                          fontSize: 18,
                          fontWeight: FontWeight.w600,
                        ),
                      ),
                    ],
                    if (details.isNotEmpty)
                      Padding(
                        padding: const EdgeInsets.only(top: 8),
                        child: Text(
                          details.join(' · '),
                          style: const TextStyle(color: Color(0xff5a6a7a)),
                        ),
                      ),
                    if (row['strength'] is Map)
                      ...object(row['strength']).entries.map(
                        (e) => Padding(
                          padding: const EdgeInsets.only(top: 10),
                          child: Column(
                            crossAxisAlignment: CrossAxisAlignment.start,
                            children: [
                              Text('${humanize(e.key)}  ${e.value}/100'),
                              const SizedBox(height: 4),
                              LinearProgressIndicator(
                                value: (e.value as num) / 100,
                                minHeight: 6,
                                color: gold,
                                backgroundColor: const Color(0xffe8edf3),
                              ),
                            ],
                          ),
                        ),
                      ),
                    if (row['status'] != null)
                      Padding(
                        padding: const EdgeInsets.only(top: 8),
                        child: Text(
                          statusLabel(module.type, number(row, 'status')),
                          style: TextStyle(
                            color: number(row, 'status') == 1
                                ? const Color(0xff15803d)
                                : Colors.blueGrey,
                            fontWeight: FontWeight.bold,
                            fontSize: 12,
                          ),
                        ),
                      ),
                  ],
                ),
              ),
              if (onEdit != null)
                IconButton(
                  tooltip: 'Edit',
                  onPressed: onEdit,
                  icon: const Icon(Icons.edit_outlined),
                )
              else
                const Icon(Icons.chevron_right),
            ],
          ),
        ),
      ),
    );
  }
}

String statusLabel(String type, int status) {
  final labels = ['Tournament', 'Series'].contains(type)
      ? ['Draft', 'Scheduled', 'In progress', 'Completed']
      : ['Setup', 'In progress', 'Completed', 'Abandoned'];
  return status >= 0 && status < labels.length ? labels[status] : 'Unknown';
}
