import 'dart:convert';

import 'package:material_ui/material_ui.dart';

import '../core/app_state.dart';
import '../core/models.dart';
import '../core/scoring.dart';
import '../core/store.dart';
import 'app.dart';
import 'catalog.dart';

class ScoringPage extends StatefulWidget {
  const ScoringPage({
    super.key,
    required this.state,
    required this.module,
    required this.record,
  });
  final AppState state;
  final Module module;
  final Json record;
  @override
  State<ScoringPage> createState() => _ScoringPageState();
}

class _ScoringPageState extends State<ScoringPage> {
  Json parent = {}, innings = {};
  List<Json> balls = [],
      allBalls = [],
      players = [],
      teams = [],
      inningsList = [],
      links = [];
  String? striker, nonStriker, bowler;
  String? error;
  bool loading = true, busy = false;
  bool get nets => widget.module.type == 'NetSession';
  String get id => textOf(widget.record, 'id');
  AppState get state => widget.state;
  String get ballType => nets ? 'NetDelivery' : 'Delivery';
  InningsTotal get total => InningsTotal.from(balls);
  @override
  void initState() {
    super.initState();
    load();
  }

  void ensureOwner() {
    state.ensureCanWrite();
    if (parent['startedByUserId'] != null &&
        parent['startedByUserId'] != state.session!.userId) {
      throw const ApiFailure(
        'Only the admin who started this match can continue it.',
      );
    }
    if (parent['startedOnDeviceId'] != null &&
        parent['startedOnDeviceId'] != state.deviceId) {
      throw const ApiFailure(
        'Continue this match on the device where it was started.',
      );
    }
    if (number(parent, 'status') >= 2) {
      throw const ApiFailure('This match or session is completed.');
    }
  }

  Future<void> load() async {
    try {
      parent = await state.store.get(state.scope, widget.module.type, id) ?? {};
      ensureOwner();
      if (players.isEmpty) {
        players = await state.store.all(state.scope, 'Player');
      }
      if (teams.isEmpty) teams = await state.store.all(state.scope, 'Team');
      if (links.isEmpty) {
        links = await state.store.all(state.scope, 'TeamPlayer');
      }
      if (!nets && parent['squadRosterJson'] != null) {
        final frozen = object(jsonDecode(parent['squadRosterJson']));
        players = [
          ...objects(frozen['teamAPlayers']),
          ...objects(frozen['teamBPlayers']),
        ];
        teams = [
          for (final side in ['A', 'B'])
            {
              'id': frozen['team${side}Id'],
              'name': frozen['team${side}Name'],
              'playingPlayerIds': objects(frozen['team${side}Players'])
                  .map((p) => p['id'])
                  .toList(),
            },
        ];
      }
      if (nets && parent['playerRosterJson'] != null) {
        players = objects(
          object(jsonDecode(parent['playerRosterJson']))['players'],
        );
      }
      allBalls =
          (await state.store.related(
            state.scope,
            ballType,
            nets ? 'sessionId' : 'matchId',
            id,
          ))..sort(
            (a, b) => number(a, 'sequence').compareTo(number(b, 'sequence')),
          );
      if (!nets) {
        inningsList =
            (await state.store.related(state.scope, 'Innings', 'matchId', id))
              ..sort(
                (a, b) => number(
                  a,
                  'inningsNumber',
                ).compareTo(number(b, 'inningsNumber')),
              );
        innings = inningsList.isEmpty ? {} : inningsList.last;
      }
      balls = nets
          ? allBalls
          : allBalls.where((b) => b['inningsId'] == innings['id']).toList();
      if (balls.isNotEmpty) {
        final last = balls.last, next = nextStrike(last, total.legalBalls);
        striker = next.striker.isEmpty ? null : next.striker;
        nonStriker = next.nonStriker.isEmpty ? null : next.nonStriker;
        bowler = last['isLegalDelivery'] == true && total.legalBalls % 6 == 0
            ? null
            : textOf(last, 'bowlerId');
      } else {
        striker = null;
        nonStriker = null;
        bowler = null;
      }
      if (mounted) setState(() => error = null);
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => loading = false);
    }
  }

  List<Json> roster(Object? team) {
    if (nets) return players;
    final found = teams.where((t) => t['id'] == team);
    final row = found.isEmpty ? <String, dynamic>{} : found.first;
    final teamLinks = links.where((l) => l['teamId'] == team).toList();
    var ids = List<String>.from(
      row['playingPlayerIds'] as List? ??
          teamLinks
              .where((l) => l['isPlaying'] == true)
              .map((l) => l['playerId'] as String)
              .toList(),
    );
    if (ids.isEmpty) {
      ids = List<String>.from(
        row['playerIds'] as List? ??
            teamLinks.map((l) => l['playerId'] as String).toList(),
      );
    }
    return players.where((p) => ids.contains(p['id'])).toList();
  }

  List<Json> get batters => roster(innings['battingTeamId'])
      .where(
        (p) =>
            !balls.any(
              (b) =>
                  b['isWicket'] == true &&
                  (b['dismissedPlayerId'] ?? b['batterId']) == p['id'],
            ) ||
            nets,
      )
      .toList();
  List<Json> get bowlers => roster(innings['bowlingTeamId']);
  String teamName(Object? id) =>
      teams.where((t) => t['id'] == id).map(titleFor).firstOrNull ?? 'Team';
  Future<void> startInnings({bool followOn = false}) async {
    try {
      ensureOwner();
      if (!nets && innings.isNotEmpty && innings['isCompleted'] != true) {
        throw const ApiFailure('Finish the current innings first.');
      }
      final first = inningsList.isEmpty;
      if (!nets &&
          inningsList.length >= (number(parent, 'format') == 1 ? 4 : 2)) {
        throw const ApiFailure('All innings have already been played.');
      }
      if (!nets &&
          number(parent, 'oversMode') == 1 &&
          InningsTotal.from(allBalls).legalBalls >=
              number(parent, 'oversLimit') * 6) {
        throw const ApiFailure('No balls remain in the shared match pool.');
      }
      if (followOn && !followOnAvailable(parent, inningsList, allBalls)) {
        throw const ApiFailure(
          'Follow-on is only available after a first-innings lead.',
        );
      }
      final toss = parent['tossWinnerTeamId'];
      if (!nets && first && toss == null) {
        throw const ApiFailure(
          'Set the toss winner in match details before starting.',
        );
      }
      final batting = first
          ? (parent['tossWinnerBatsFirst'] == false
                ? (toss == parent['teamAId']
                      ? parent['teamBId']
                      : parent['teamAId'])
                : toss)
          : followOn
          ? innings['battingTeamId']
          : innings['bowlingTeamId'];
      final bowling = batting == parent['teamAId']
          ? parent['teamBId']
          : parent['teamAId'];
      if (!nets && (roster(batting).length < 2 || roster(bowling).isEmpty)) {
        throw const ApiFailure(
          'Select team squads before scoring. Each batting side needs at least two players.',
        );
      }
      final now = DateTime.now().toIso8601String();
      setState(() => busy = true);
      final snapshot = !nets && parent['squadRosterJson'] == null
          ? await state.captureRoster(parent)
          : parent['squadRosterJson'];
      final match = {
        ...parent,
        'status': 1,
        'version': number(parent, 'version') + 1,
        'updatedAtUtc': now,
        'startedByUserId': parent['startedByUserId'] ?? state.session!.userId,
        'startedOnDeviceId': parent['startedOnDeviceId'] ?? state.deviceId,
        if (!nets) 'squadRosterJson': snapshot,
      };
      final next = <String, dynamic>{
        'id': uuid.v4(),
        'leagueId': state.leagueId,
        'matchId': id,
        'inningsNumber': inningsList.length + 1,
        'battingTeamId': batting,
        'bowlingTeamId': bowling,
        'isCompleted': false,
        'isFollowOn': followOn,
        'startedAtUtc': now,
      };
      await state.store.saveBatch(state.scope, [
        (type: widget.module.type, data: match, delete: false),
        if (!nets) (type: 'Innings', data: next, delete: false),
      ]);
      await load();
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  bool get atLimit {
    if (nets) return false;
    final target = chaseTarget(parent, inningsList, allBalls);
    if (target != null && total.runs >= target) return true;
    if (innings['isCompleted'] == true) return true;
    final remaining = batters.length;
    if (remaining <
        (parent['lastBatsmanCanBatAsSingleWicket'] == true ? 1 : 2)) {
      return true;
    }
    final mode = number(parent, 'oversMode');
    if (mode != 2 &&
        (mode == 1
                ? InningsTotal.from(allBalls).legalBalls
                : total.legalBalls) >=
            number(parent, 'oversLimit', 20) * 6) {
      return true;
    }
    return false;
  }

  Future<void> recordBall({
    int runs = 0,
    int extra = 0,
    int extraRuns = 0,
    int wicket = 0,
    String? dismissed,
    String? fielder,
  }) async {
    if (busy) return;
    try {
      ensureOwner();
      if (!nets && innings.isEmpty) {
        throw const ApiFailure('Start the innings first.');
      }
      if (atLimit) {
        throw const ApiFailure(
          'This innings has ended. Finish innings to continue.',
        );
      }
      final single =
          !nets &&
          parent['lastBatsmanCanBatAsSingleWicket'] == true &&
          batters.length == 1;
      if (striker == null ||
          bowler == null ||
          (!nets && !single && nonStriker == null)) {
        throw const ApiFailure(
          'Choose the batter, non-striker and bowler first.',
        );
      }
      if (striker == bowler || (!nets && striker == nonStriker)) {
        throw const ApiFailure('Choose different players for each position.');
      }
      if (!batters.any((p) => p['id'] == striker) ||
          !bowlers.any((p) => p['id'] == bowler)) {
        throw const ApiFailure('Select players from the current squads.');
      }
      final max = number(parent, 'bowlerMaxOvers');
      if (!nets &&
          max > 0 &&
          balls
                  .where(
                    (b) =>
                        b['bowlerId'] == bowler && b['isLegalDelivery'] == true,
                  )
                  .length >=
              max * 6) {
        throw const ApiFailure('This bowler has reached the over limit.');
      }
      final legal = extra != 1 && extra != 2;
      if (extra == 2 && wicket != 0 && wicket != 4) {
        throw const ApiFailure(
          'Only a run out can be recorded from the available dismissals on a no ball.',
        );
      }
      if (extra == 1 && [1, 2, 3].contains(wicket)) {
        throw const ApiFailure('That dismissal cannot happen on a wide.');
      }
      setState(() {
        busy = true;
        error = null;
      });
      final row = <String, dynamic>{
        'id': uuid.v4(),
        'leagueId': state.leagueId,
        if (nets) 'sessionId': id,
        if (!nets) 'matchId': id,
        if (!nets) 'inningsId': innings['id'],
        'sequence': allBalls.isEmpty
            ? 1
            : number(allBalls.last, 'sequence') + 1,
        'overNumber': total.legalBalls ~/ 6,
        'ballInOver': total.legalBalls % 6 + (legal ? 1 : 0),
        'batterId': striker,
        'nonStrikerId': nets
            ? striker
            : single
            ? striker
            : nonStriker,
        'bowlerId': bowler,
        'runsOffBat': runs,
        'extraType': extra,
        'extraRuns': extraRuns,
        'isWicket': wicket != 0,
        'wicketType': wicket,
        'dismissedPlayerId': wicket != 0 ? dismissed ?? striker : null,
        'fielderId': fielder,
        'isDroppedCatch': false,
        'isLegalDelivery': legal,
        'shotZone': 0,
        'createdAtUtc': DateTime.now().toIso8601String(),
        'version': 1,
      };
      final changes = [(type: ballType, data: row, delete: false)];
      if (number(parent, 'status') == 0 ||
          parent['startedByUserId'] == null ||
          parent['startedOnDeviceId'] == null) {
        changes.insert(0, (
          type: widget.module.type,
          data: {
            ...parent,
            'status': 1,
            'startedByUserId':
                parent['startedByUserId'] ?? state.session!.userId,
            'startedOnDeviceId': parent['startedOnDeviceId'] ?? state.deviceId,
            'version': number(parent, 'version') + 1,
          },
          delete: false,
        ));
      }
      await state.store.saveBatch(state.scope, changes);
      state.markDataChanged();
      await load();
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> undo() async {
    if (balls.isEmpty || busy) return;
    try {
      ensureOwner();
      setState(() => busy = true);
      final undone = balls.last;
      await state.store.saveBatch(state.scope, [
        (type: ballType, data: undone, delete: true),
        if (parent['startedByUserId'] == null ||
            parent['startedOnDeviceId'] == null)
          (
            type: widget.module.type,
            data: {
              ...parent,
              'startedByUserId':
                  parent['startedByUserId'] ?? state.session!.userId,
              'startedOnDeviceId':
                  parent['startedOnDeviceId'] ?? state.deviceId,
              'version': number(parent, 'version') + 1,
            },
            delete: false,
          ),
      ]);
      state.markDataChanged();
      await load();
      if (mounted) {
        setState(() {
          striker = textOf(undone, 'batterId');
          nonStriker = undone['nonStrikerId'] == striker
              ? null
              : textOf(undone, 'nonStrikerId');
          bowler = textOf(undone, 'bowlerId');
        });
      }
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> finish({bool match = false}) async {
    match =
        match ||
        (!nets &&
            (inningsList.length >= (number(parent, 'format') == 1 ? 4 : 2) ||
                (number(parent, 'oversMode') == 1 &&
                    InningsTotal.from(allBalls).legalBalls >=
                        number(parent, 'oversLimit') * 6)));
    final yes = await showDialog<bool>(
      context: context,
      builder: (context) => AlertDialog(
        title: Text(
          match ? 'Complete ${nets ? 'session' : 'match'}?' : 'Finish innings?',
        ),
        content: const Text('Confirm the current score before continuing.'),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(context, false),
            child: const Text('Cancel'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(context, true),
            child: const Text('Confirm'),
          ),
        ],
      ),
    );
    if (yes != true) return;
    try {
      ensureOwner();
      setState(() => busy = true);
      await state.store.saveBatch(state.scope, [
        if (!nets && innings.isNotEmpty)
          ...(match ? inningsList : [innings]).map(
            (i) => (
              type: 'Innings',
              data: {...i, 'isCompleted': true},
              delete: false,
            ),
          ),
        if (match)
          (
            type: widget.module.type,
            data: {
              ...parent,
              'status': 2,
              'startedByUserId':
                  parent['startedByUserId'] ?? state.session!.userId,
              'startedOnDeviceId':
                  parent['startedOnDeviceId'] ?? state.deviceId,
              'version': number(parent, 'version') + 1,
              'updatedAtUtc': DateTime.now().toIso8601String(),
            },
            delete: false,
          ),
      ]);
      if (match && mounted) {
        state.markDataChanged();
        Navigator.pop(context);
      } else {
        await load();
      }
    } catch (e) {
      if (mounted) setState(() => error = e.toString());
    } finally {
      if (mounted) setState(() => busy = false);
    }
  }

  Future<void> extras(int kind) async {
    var amount = kind <= 2 ? 1 : 0, batRuns = 0;
    final yes = await showDialog<bool>(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, set) => AlertDialog(
          title: Text(['', 'Wide', 'No ball', 'Byes', 'Leg byes'][kind]),
          content: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              DropdownButtonFormField<int>(
                initialValue: amount,
                decoration: const InputDecoration(
                  labelText: 'Extra runs (including penalty)',
                ),
                items: List.generate(
                  8,
                  (i) => DropdownMenuItem(value: i, child: Text('$i')),
                ),
                onChanged: (v) => set(() => amount = v!),
              ),
              if (kind == 2)
                DropdownButtonFormField<int>(
                  initialValue: 0,
                  decoration: const InputDecoration(labelText: 'Runs off bat'),
                  items: [0, 1, 2, 3, 4, 6]
                      .map((i) => DropdownMenuItem(value: i, child: Text('$i')))
                      .toList(),
                  onChanged: (v) => set(() => batRuns = v!),
                ),
            ],
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Cancel'),
            ),
            FilledButton(
              onPressed: amount < 1 ? null : () => Navigator.pop(context, true),
              child: const Text('Record'),
            ),
          ],
        ),
      ),
    );
    if (yes == true) {
      await recordBall(runs: batRuns, extra: kind, extraRuns: amount);
    }
  }

  Future<void> wicket() async {
    var type = 1;
    String? dismissed = striker, fielder;
    final yes = await showDialog<bool>(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, set) => AlertDialog(
          title: const Text('Wicket'),
          content: SizedBox(
            width: 400,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                DropdownButtonFormField<int>(
                  initialValue: 1,
                  decoration: const InputDecoration(labelText: 'Dismissal'),
                  items: List.generate(
                    8,
                    (i) => DropdownMenuItem(
                      value: i + 1,
                      child: Text(wicketLabel(i + 1)),
                    ),
                  ),
                  onChanged: (v) => set(() => type = v!),
                ),
                const SizedBox(height: 12),
                DropdownButtonFormField<String>(
                  initialValue: dismissed,
                  decoration: const InputDecoration(
                    labelText: 'Dismissed player',
                  ),
                  items: batters
                      .where((p) => p['id'] == striker || p['id'] == nonStriker)
                      .map(
                        (p) => DropdownMenuItem(
                          value: textOf(p, 'id'),
                          child: Text(titleFor(p)),
                        ),
                      )
                      .toList(),
                  onChanged: (v) => set(() => dismissed = v),
                ),
                const SizedBox(height: 12),
                DropdownButtonFormField<String>(
                  decoration: const InputDecoration(labelText: 'Fielder'),
                  items: bowlers
                      .map(
                        (p) => DropdownMenuItem(
                          value: textOf(p, 'id'),
                          child: Text(titleFor(p)),
                        ),
                      )
                      .toList(),
                  onChanged: (v) => set(() => fielder = v),
                ),
              ],
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(context, false),
              child: const Text('Cancel'),
            ),
            FilledButton(
              onPressed:
                  dismissed == null ||
                      ([2, 4, 5].contains(type) && fielder == null)
                  ? null
                  : () => Navigator.pop(context, true),
              child: const Text('Record wicket'),
            ),
          ],
        ),
      ),
    );
    if (yes == true) {
      await recordBall(wicket: type, dismissed: dismissed, fielder: fielder);
    }
  }

  Widget picker(
    String label,
    String? value,
    List<Json> rows,
    ValueChanged<String?> callback,
  ) => DropdownButtonFormField<String>(
    key: ValueKey('$label:$value:${rows.length}'),
    initialValue: rows.any((p) => p['id'] == value) ? value : null,
    isExpanded: true,
    decoration: InputDecoration(labelText: label),
    items: rows
        .map(
          (p) => DropdownMenuItem(
            value: textOf(p, 'id'),
            child: Text(titleFor(p), overflow: TextOverflow.ellipsis),
          ),
        )
        .toList(),
    onChanged: busy ? null : callback,
  );
  @override
  Widget build(BuildContext context) => Scaffold(
    appBar: AppBar(title: Text(nets ? 'Nets scoring' : 'Match scoring')),
    body: loading
        ? const Center(child: CircularProgressIndicator())
        : ListView(
            padding: const EdgeInsets.all(20),
            children: [
              Card(
                color: navy,
                child: Padding(
                  padding: const EdgeInsets.all(24),
                  child: Column(
                    children: [
                      Text(
                        nets
                            ? titleFor(parent)
                            : teamName(innings['battingTeamId']),
                        style: const TextStyle(
                          color: Colors.white,
                          fontSize: 18,
                        ),
                      ),
                      const SizedBox(height: 8),
                      Text(
                        '${total.runs}/${total.wickets}',
                        style: const TextStyle(
                          color: lime,
                          fontSize: 56,
                          fontWeight: FontWeight.bold,
                        ),
                      ),
                      Text(
                        '${total.overs} overs · RR ${total.runRate.toStringAsFixed(2)}',
                        style: const TextStyle(color: Colors.white70),
                      ),
                      const SizedBox(height: 12),
                      Wrap(
                        spacing: 8,
                        children: balls.reversed
                            .take(12)
                            .toList()
                            .reversed
                            .map(
                              (b) => Chip(
                                label: Text(
                                  b['isWicket'] == true
                                      ? 'W'
                                      : number(b, 'extraType') > 0
                                      ? '${number(b, 'runsOffBat') + number(b, 'extraRuns')}+'
                                      : '${number(b, 'runsOffBat')}',
                                ),
                              ),
                            )
                            .toList(),
                      ),
                    ],
                  ),
                ),
              ),
              if (error != null)
                Padding(
                  padding: const EdgeInsets.symmetric(vertical: 12),
                  child: Text(
                    error!,
                    style: const TextStyle(color: Colors.red),
                  ),
                ),
              if (!nets && followOnAvailable(parent, inningsList, allBalls))
                OutlinedButton(
                  onPressed: busy ? null : () => startInnings(followOn: true),
                  child: const Text('Enforce follow-on'),
                ),
              if (!nets && chaseTarget(parent, inningsList, allBalls) != null)
                Padding(
                  padding: const EdgeInsets.symmetric(vertical: 12),
                  child: Text(
                    total.runs >= chaseTarget(parent, inningsList, allBalls)!
                        ? 'Target achieved'
                        : 'Target ${chaseTarget(parent, inningsList, allBalls)} · Need ${chaseTarget(parent, inningsList, allBalls)! - total.runs} runs',
                    style: const TextStyle(
                      fontSize: 18,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                ),
              if (!nets && (innings.isEmpty || innings['isCompleted'] == true))
                FilledButton(
                  onPressed:
                      busy ||
                          inningsList.length >=
                              (number(parent, 'format') == 1 ? 4 : 2)
                      ? null
                      : startInnings,
                  child: Text(
                    innings.isEmpty ? 'Start innings' : 'Start next innings',
                  ),
                )
              else ...[
                const SizedBox(height: 16),
                picker(
                  'Batter',
                  striker,
                  batters,
                  (v) => setState(() => striker = v),
                ),
                const SizedBox(height: 12),
                if (!nets) ...[
                  picker(
                    'Non-striker',
                    nonStriker,
                    batters,
                    (v) => setState(() => nonStriker = v),
                  ),
                  const SizedBox(height: 12),
                ],
                picker(
                  'Bowler',
                  bowler,
                  bowlers,
                  (v) => setState(() => bowler = v),
                ),
                const SizedBox(height: 20),
                Wrap(
                  spacing: 10,
                  runSpacing: 10,
                  children: [
                    ...[0, 1, 2, 3, 4, 6].map(
                      (run) => SizedBox(
                        width: 72,
                        height: 60,
                        child: FilledButton(
                          onPressed: busy || atLimit
                              ? null
                              : () => recordBall(runs: run),
                          child: Text(
                            '$run',
                            style: const TextStyle(
                              fontSize: 24,
                              fontWeight: FontWeight.bold,
                            ),
                          ),
                        ),
                      ),
                    ),
                    for (var kind = 1; kind <= 4; kind++)
                      OutlinedButton(
                        onPressed: busy || atLimit ? null : () => extras(kind),
                        child: Text(
                          ['', 'Wide', 'No ball', 'Byes', 'Leg byes'][kind],
                        ),
                      ),
                    OutlinedButton(
                      onPressed: busy || atLimit ? null : wicket,
                      child: const Text(
                        'Wicket',
                        style: TextStyle(color: Colors.red),
                      ),
                    ),
                  ],
                ),
                const SizedBox(height: 16),
                OutlinedButton.icon(
                  onPressed: busy || balls.isEmpty ? null : undo,
                  icon: const Icon(Icons.undo),
                  label: const Text('Undo last ball'),
                ),
                if (!nets)
                  OutlinedButton(
                    onPressed: busy ? null : finish,
                    child: const Text('Finish innings'),
                  ),
              ],
              const SizedBox(height: 12),
              OutlinedButton(
                onPressed: busy ? null : () => finish(match: true),
                child: Text('Complete ${nets ? 'session' : 'match'}'),
              ),
              if (busy) const LinearProgressIndicator(),
            ],
          ),
  );
}
