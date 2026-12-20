import 'models.dart';
import 'store.dart';

/// Circle scheduling preserves a bye for odd team counts.
List<List<(String, String)>> circleRounds(List<String> teams) {
  if (teams.toSet().length != teams.length || teams.length < 2) {
    throw const ApiFailure('Select at least two different teams.');
  }
  final ring = <String?>[...teams, if (teams.length.isOdd) null];
  final rounds = <List<(String, String)>>[];
  for (var round = 0; round < ring.length - 1; round++) {
    final pairs = <(String, String)>[];
    for (var i = 0; i < ring.length ~/ 2; i++) {
      final a = ring[i], b = ring[ring.length - 1 - i];
      if (a != null && b != null) pairs.add((a, b));
    }
    rounds.add(pairs);
    ring.insert(1, ring.removeLast());
  }
  return rounds;
}

List<Json> buildFixtures(String type, Json event, List<Json> members) {
  var sequence = 0;
  Json fixture({
    String? a,
    String? b,
    String? slotA,
    String? slotB,
    int stage = 0,
    int? group,
    required String label,
  }) => {
    'id': uuid.v4(),
    'leagueId': event['leagueId'],
    type == 'Series' ? 'seriesId' : 'tournamentId': event['id'],
    'sequence': ++sequence,
    'label': label,
    'teamAId': a,
    'teamBId': b,
    if (type == 'Tournament') 'stage': stage,
    if (type == 'Tournament') 'groupNumber': group,
    if (type == 'Tournament') 'teamASlot': slotA,
    if (type == 'Tournament') 'teamBSlot': slotB,
    'matchId': null,
  };
  if (type == 'Series') {
    return List.generate(
      number(event, 'matchCount', 3),
      (i) => fixture(
        a: textOf(event, 'teamAId'),
        b: textOf(event, 'teamBId'),
        label: 'Match ${i + 1}',
      ),
    );
  }
  final rows = <Json>[];
  final groups = number(event, 'groupCount', 1),
      legs = number(event, 'roundRobinType') == 1 ? 2 : 1;
  if (number(event, 'roundRobinType') == 2) {
    throw const ApiFailure(
      'Custom tournament pairing is not available in this Flutter build yet.',
    );
  }
  for (var g = 1; g <= groups; g++) {
    final ids = members
        .where((m) => number(m, 'groupNumber', 1) == g)
        .map((m) => textOf(m, 'teamId'))
        .toList();
    for (var leg = 0; leg < legs; leg++) {
      for (final round in circleRounds(ids)) {
        for (final pair in round) {
          rows.add(
            fixture(
              a: leg == 0 ? pair.$1 : pair.$2,
              b: leg == 0 ? pair.$2 : pair.$1,
              group: g,
              label:
                  '${groups == 1 ? 'Round robin' : 'Group $g'}${legs == 2 ? ' · Leg ${leg + 1}' : ''}',
            ),
          );
        }
      }
    }
  }
  String seed(int n) => 'Seed $n';
  String group(int g, int n) => 'Group $g (Top $n)';
  void knockout(int stage, String label, String a, String b) =>
      rows.add(fixture(stage: stage, label: label, slotA: a, slotB: b));
  final kind = number(event, 'knockoutFormat', 2);
  if (kind == 4) return rows;
  if (kind == 0) {
    final pairs = groups == 2
        ? [
            (group(1, 1), group(2, 4)),
            (group(1, 4), group(2, 1)),
            (group(1, 2), group(2, 3)),
            (group(1, 3), group(2, 2)),
          ]
        : groups == 4
        ? [
            (group(1, 1), group(4, 2)),
            (group(2, 2), group(3, 1)),
            (group(1, 2), group(4, 1)),
            (group(2, 1), group(3, 2)),
          ]
        : [
            (seed(1), seed(8)),
            (seed(4), seed(5)),
            (seed(2), seed(7)),
            (seed(3), seed(6)),
          ];
    for (var i = 0; i < 4; i++) {
      knockout(3, 'Quarter-final ${i + 1}', pairs[i].$1, pairs[i].$2);
    }
    knockout(1, 'Semi-final 1', 'QF1 Winner', 'QF2 Winner');
    knockout(1, 'Semi-final 2', 'QF3 Winner', 'QF4 Winner');
    knockout(2, 'Final', 'SF1 Winner', 'SF2 Winner');
  } else if (kind == 1) {
    final pairs = groups == 2
        ? [(group(1, 1), group(2, 2)), (group(1, 2), group(2, 1))]
        : [(seed(1), seed(2)), (seed(3), seed(4))];
    knockout(4, 'Playoff 1', pairs[0].$1, pairs[0].$2);
    knockout(4, 'Playoff 2', pairs[1].$1, pairs[1].$2);
    knockout(1, 'Semi-final', 'Playoff 1 Loser', 'Playoff 2 Winner');
    knockout(2, 'Final', 'Playoff 1 Winner', 'Semi Winner');
  } else if (kind == 2) {
    final pairs = groups == 2
        ? [(group(1, 1), group(2, 2)), (group(1, 2), group(2, 1))]
        : groups == 4
        ? [(group(1, 1), group(4, 1)), (group(2, 1), group(3, 1))]
        : [(seed(1), seed(4)), (seed(2), seed(3))];
    knockout(1, 'Semi-final 1', pairs[0].$1, pairs[0].$2);
    knockout(1, 'Semi-final 2', pairs[1].$1, pairs[1].$2);
    knockout(2, 'Final', 'SF1 Winner', 'SF2 Winner');
  } else {
    knockout(
      2,
      'Final',
      groups == 2 ? group(1, 1) : seed(1),
      groups == 2 ? group(2, 1) : seed(2),
    );
  }
  return rows;
}
