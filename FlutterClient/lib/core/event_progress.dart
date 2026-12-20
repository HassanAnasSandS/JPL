import 'models.dart';

/// Local event results use MAUI's points, legal-ball NRR and runs-for tiebreak.
class EventProgress {
  EventProgress(this.event, this.fixtures, this.standings);
  final Json event;
  final List<Json> fixtures, standings;
}

EventProgress calculateEventProgress(
  String type,
  Json event,
  List<Json> members,
  List<Json> fixtures,
  List<Json> matches,
  List<Json> innings,
  List<Json> balls,
) {
  final series = type == 'Series';
  final byMatch = {for (final m in matches) textOf(m, 'id'): m};
  final byInnings = {for (final i in innings) textOf(i, 'id'): i};
  final totals = <String, Map<String, (int, int)>>{};
  for (final ball in balls) {
    final inn = byInnings[ball['inningsId']];
    if (inn == null) continue;
    final match = totals.putIfAbsent(textOf(inn, 'matchId'), () => {});
    final team = textOf(inn, 'battingTeamId');
    final old = match[team] ?? (0, 0);
    match[team] = (
      old.$1 + number(ball, 'runsOffBat') + number(ball, 'extraRuns'),
      old.$2 + (ball['isLegalDelivery'] == true ? 1 : 0),
    );
  }
  final rows = <String, Json>{};
  for (final member
      in series
          ? <Json>[
              {'teamId': event['teamAId']},
              {'teamId': event['teamBId']},
            ]
          : members) {
    rows[textOf(member, 'teamId')] = {
      'teamId': member['teamId'],
      'groupNumber': number(member, 'groupNumber', 1),
      'played': 0,
      'won': 0,
      'lost': 0,
      'tied': 0,
      'points': 0,
      'runsFor': 0,
      'runsAgainst': 0,
      'ballsFor': 0,
      'ballsAgainst': 0,
      'netRunRate': 0.0,
    };
  }
  bool completed(Json f) =>
      number(byMatch[f['matchId']] ?? {}, 'status', -1) == 2;
  bool decided(Json f) =>
      [2, 3].contains(number(byMatch[f['matchId']] ?? {}, 'status', -1));
  final groups = fixtures
      .where((f) => series || number(f, 'stage') == 0)
      .toList();
  for (final f in groups.where(completed)) {
    final m = byMatch[f['matchId']]!;
    if (!innings.any((i) => i['matchId'] == m['id'])) continue;
    final a = rows[m['teamAId']], b = rows[m['teamBId']];
    if (a == null || b == null) continue;
    final ta = totals[m['id']]?[m['teamAId']] ?? (0, 0);
    final tb = totals[m['id']]?[m['teamBId']] ?? (0, 0);
    for (final pair in [(a, ta, tb), (b, tb, ta)]) {
      final r = pair.$1, own = pair.$2, other = pair.$3;
      for (final increment in <String, int>{
        'played': 1,
        'runsFor': own.$1,
        'runsAgainst': other.$1,
        'ballsFor': own.$2,
        'ballsAgainst': other.$2,
        if (own.$1 > other.$1) 'won': 1,
        if (own.$1 < other.$1) 'lost': 1,
        if (own.$1 == other.$1) 'tied': 1,
        'points': own.$1 == other.$1
            ? 1
            : own.$1 > other.$1
            ? 2
            : 0,
      }.entries) {
        r[increment.key] = number(r, increment.key) + increment.value;
      }
    }
  }
  double rate(Json r, String runs, String balls) =>
      number(r, balls) == 0 ? 0 : number(r, runs) * 6 / number(r, balls);
  for (final row in rows.values) {
    row['netRunRate'] =
        rate(row, 'runsFor', 'ballsFor') -
        rate(row, 'runsAgainst', 'ballsAgainst');
  }
  int compare(Json a, Json b) {
    var c = number(b, 'points').compareTo(number(a, 'points'));
    if (c == 0 && series) c = number(b, 'won').compareTo(number(a, 'won'));
    if (c == 0) {
      c = (b['netRunRate'] as double).compareTo(a['netRunRate'] as double);
    }
    if (c == 0) c = number(b, 'runsFor').compareTo(number(a, 'runsFor'));
    return c;
  }

  final standings = rows.values.toList()
    ..sort((a, b) {
      final group = number(
        a,
        'groupNumber',
      ).compareTo(number(b, 'groupNumber'));
      return group == 0 ? compare(a, b) : group;
    });
  final ranks = <int, int>{};
  for (final row in standings) {
    final g = number(row, 'groupNumber');
    row['rank'] = ranks[g] = (ranks[g] ?? 0) + 1;
  }
  String? winner(Json f, {bool breakTie = true}) {
    if (!completed(f)) return null;
    final m = byMatch[f['matchId']]!;
    if (!innings.any((i) => i['matchId'] == m['id'])) return null;
    final a = textOf(m, 'teamAId'), b = textOf(m, 'teamBId');
    final ra = totals[m['id']]?[a]?.$1 ?? 0, rb = totals[m['id']]?[b]?.$1 ?? 0;
    if (ra != rb) return ra > rb ? a : b;
    if (!breakTie) return null;
    if (!rows.containsKey(a) || !rows.containsKey(b)) return null;
    return compare(rows[a]!, rows[b]!) <= 0 ? a : b;
  }

  final result = fixtures.map((f) => <String, dynamic>{...f}).toList()
    ..sort((a, b) => number(a, 'sequence').compareTo(number(b, 'sequence')));
  final groupDone = groups.isNotEmpty && groups.every(completed);
  String? slot(String label) {
    final seed = RegExp(r'^Seed (\d+)$').firstMatch(label);
    if (seed != null) {
      final index = int.parse(seed[1]!) - 1;
      return index >= 0 && index < standings.length
          ? textOf(standings[index], 'teamId')
          : null;
    }
    final group = RegExp(r'^Group (\d+) \(Top (\d+)\)$').firstMatch(label);
    if (group != null) {
      final found = standings.where(
        (r) =>
            number(r, 'groupNumber') == int.parse(group[1]!) &&
            number(r, 'rank') == int.parse(group[2]!),
      );
      return found.isEmpty ? null : textOf(found.first, 'teamId');
    }
    final source = RegExp(r'^(.*?) (Winner|Loser)$').firstMatch(label);
    if (source == null) return null;
    var name = source[1]!;
    name = name
        .replaceFirst('QF', 'Quarter-final ')
        .replaceFirst('SF', 'Semi-final ');
    if (name == 'Semi') name = 'Semi-final';
    final found = result.where((f) => textOf(f, 'label') == name);
    if (found.isEmpty) return null;
    final f = found.first, w = winner(f);
    if (w == null || source[2] == 'Winner') return w;
    return textOf(f, f['teamAId'] == w ? 'teamBId' : 'teamAId');
  }

  if (!series && groupDone) {
    for (final f in result.where(
      (f) => number(f, 'stage') != 0 && f['matchId'] == null,
    )) {
      f['teamAId'] = slot(textOf(f, 'teamASlot')) ?? f['teamAId'];
      f['teamBId'] = slot(textOf(f, 'teamBSlot')) ?? f['teamBId'];
    }
    for (final r in standings) {
      r['qualMark'] = number(r, 'rank') <= number(event, 'qualifyPerGroup')
          ? 'Q'
          : 'E';
    }
  }
  final next = <String, dynamic>{...event};
  if (series && result.isNotEmpty && result.every(decided)) {
    final a = rows[event['teamAId']]!, b = rows[event['teamBId']]!;
    final aw = number(a, 'won'), bw = number(b, 'won');
    next.addAll({
      'status': 3,
      'isTied': aw == bw,
      'winnerTeamId': aw == bw
          ? null
          : aw > bw
          ? event['teamAId']
          : event['teamBId'],
    });
  } else if (!series) {
    final finals = result.where((f) => number(f, 'stage') == 2);
    final champion = finals.isNotEmpty
        ? winner(finals.first)
        : number(event, 'knockoutFormat') == 4 &&
              groupDone &&
              standings.isNotEmpty
        ? textOf(standings.first, 'teamId')
        : null;
    if (champion != null) next.addAll({'status': 3, 'winnerTeamId': champion});
  }
  return EventProgress(next, result, standings);
}
