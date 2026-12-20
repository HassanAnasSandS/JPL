import 'package:flutter_test/flutter_test.dart';
import 'package:cric360_flutter/core/events.dart';
import 'package:cric360_flutter/core/strength.dart';
import 'package:cric360_flutter/core/store.dart';
import 'package:cric360_flutter/core/models.dart';

void main() {
  test('odd and even round robin gives every pair exactly one match', () {
    for (final count in [3, 4, 5, 6, 9]) {
      final teams = List.generate(count, (i) => '$i');
      final rounds = circleRounds(teams);
      final pairs = rounds.expand((r) => r).toList();
      expect(pairs.length, count * (count - 1) ~/ 2);
      expect(
        pairs.map((p) => ([p.$1, p.$2]..sort()).join(':')).toSet().length,
        pairs.length,
      );
      for (final round in rounds) {
        final players = round.expand((p) => [p.$1, p.$2]).toList();
        expect(players.toSet().length, players.length);
      }
    }
  });
  test('two-group semi-finals follow MAUI cross-group slots', () {
    final fixtures = buildFixtures(
      'Tournament',
      {'id': 't', 'groupCount': 2, 'knockoutFormat': 2, 'roundRobinType': 1},
      [
        for (var i = 0; i < 8; i++)
          {'teamId': 'team$i', 'groupNumber': i < 4 ? 1 : 2},
      ],
    );
    expect(fixtures.where((f) => f['stage'] == 0).length, 24);
    final semi = fixtures.where((f) => f['stage'] == 1).toList();
    expect(semi.first['teamASlot'], 'Group 1 (Top 1)');
    expect(semi.first['teamBSlot'], 'Group 2 (Top 2)');
    expect(fixtures.last['teamASlot'], 'SF1 Winner');
    expect(fixtures.map((f) => f['id']).toSet().length, fixtures.length);
  });
  test('series schedules requested fixture count and fixed teams', () {
    final fixtures = buildFixtures('Series', {
      'id': 's',
      'matchCount': 7,
      'teamAId': 'a',
      'teamBId': 'b',
    }, []);
    expect(fixtures.length, 7);
    expect(
      fixtures.every((f) => f['teamAId'] == 'a' && f['teamBId'] == 'b'),
      isTrue,
    );
  });
  test('composite keys do not depend on server JSON property order', () {
    expect(
      recordKey('ExpenseContribution', {'expenseId': 'e', 'playerId': 'p'}),
      recordKey('ExpenseContribution', {'playerId': 'p', 'expenseId': 'e'}),
    );
    expect(
      syncEntityId('ExpenseContribution', {'expenseId': 'e', 'playerId': 'p'}),
      'e',
    );
  });
  test('strength uses MAUI quality cap and complete league normalization', () {
    final rows = strengthScores([
      {'playerId': 'none'},
      {
        'playerId': 'strong',
        'runs': 100,
        'ballsFaced': 60,
        'inningsBatted': 4,
        'dismissals': 2,
        'highestScore': 60,
        'fours': 10,
        'sixes': 4,
        'matches': 4,
      },
      {
        'playerId': 'weak',
        'runs': 12,
        'ballsFaced': 20,
        'inningsBatted': 2,
        'dismissals': 2,
        'highestScore': 8,
        'matches': 2,
      },
    ]);
    expect(object(rows.first['strength']).values.every((s) => s == 0), isTrue);
    expect(
      object(rows[1]['strength'])['batting'],
      greaterThan(object(rows[2]['strength'])['batting']),
    );
    expect(
      rows
          .expand((r) => object(r['strength']).values)
          .every((n) => n >= 0 && n <= 100),
      isTrue,
    );
  });
}
