import 'package:flutter_test/flutter_test.dart';
import 'package:cric360_flutter/core/event_progress.dart';
import 'package:cric360_flutter/core/events.dart';
import 'package:cric360_flutter/core/models.dart';

void main() {
  test('series stays active until every fixture decided, then wins determine champion', () {
    final event = <String, dynamic>{
      'id': 's',
      'teamAId': 'a',
      'teamBId': 'b',
      'status': 2,
    };
    final fixtures = <Json>[
      {'id': 'f1', 'matchId': 'm1', 'sequence': 1},
      {'id': 'f2', 'matchId': 'm2', 'sequence': 2},
    ];
    final matches = <Json>[
      {'id': 'm1', 'teamAId': 'a', 'teamBId': 'b', 'status': 2},
      {'id': 'm2', 'teamAId': 'a', 'teamBId': 'b', 'status': 1},
    ];
    final innings = <Json>[
      {'id': 'i1', 'matchId': 'm1', 'battingTeamId': 'a'},
      {'id': 'i2', 'matchId': 'm1', 'battingTeamId': 'b'},
    ];
    final balls = <Json>[
      {'inningsId': 'i1', 'runsOffBat': 12, 'isLegalDelivery': true},
      {'inningsId': 'i2', 'runsOffBat': 8, 'isLegalDelivery': true},
    ];
    EventProgress calc() => calculateEventProgress(
      'Series',
      event,
      [],
      fixtures,
      matches,
      innings,
      balls,
    );
    expect(calc().event['status'], 2);
    matches.last['status'] =
        3; // abandoned fixture is decided, not counted as a win.
    final result = calc();
    expect(result.event['status'], 3);
    expect(result.event['winnerTeamId'], 'a');
    expect(result.standings.first['won'], 1);
  });
  test('equal series wins finish tied, not by net run rate', () {
    final result = calculateEventProgress(
      'Series',
      {'teamAId': 'a', 'teamBId': 'b', 'status': 2},
      [],
      [
        {'matchId': 'm'},
      ],
      [
        {'id': 'm', 'teamAId': 'a', 'teamBId': 'b', 'status': 2},
      ],
      [
        {'id': 'i', 'matchId': 'm', 'battingTeamId': 'a'},
      ],
      [],
    );
    expect(result.event['status'], 3);
    expect(result.event['isTied'], true);
    expect(result.event['winnerTeamId'], isNull);
  });
  for (final kind in [0, 1, 2, 3, 4]) {
    test(
      'tournament format $kind progresses through every bracket slot to champion',
      () {
        final count = kind == 0 ? 8 : 4;
        final members = List<Json>.generate(
          count,
          (i) => {'teamId': 't$i', 'groupNumber': 1},
        );
        var event = <String, dynamic>{
          'id': 't',
          'status': 2,
          'groupCount': 1,
          'knockoutFormat': kind,
          'qualifyPerGroup': count,
        };
        var fixtures = buildFixtures('Tournament', event, members);
        final matches = <Json>[], innings = <Json>[], balls = <Json>[];
        var matchNumber = 0;
        void score(Json f) {
          final id = 'm${matchNumber++}';
          f['matchId'] = id;
          matches.add({
            'id': id,
            'status': 2,
            'teamAId': f['teamAId'],
            'teamBId': f['teamBId'],
          });
          for (final side in ['A', 'B']) {
            innings.add({
              'id': '$id$side',
              'matchId': id,
              'battingTeamId': f['team${side}Id'],
            });
            balls.add({
              'inningsId': '$id$side',
              'runsOffBat': side == 'A' ? 10 : 5,
              'isLegalDelivery': true,
            });
          }
        }

        for (final f in fixtures.where((f) => f['stage'] == 0)) {
          score(f);
        }
        EventProgress calculate() => calculateEventProgress(
          'Tournament',
          event,
          members,
          fixtures,
          matches,
          innings,
          balls,
        );
        var result = calculate();
        fixtures = result.fixtures;
        for (var i = 0; i < fixtures.length; i++) {
          if (fixtures[i]['stage'] == 0) continue;
          expect(
            fixtures[i]['teamAId'],
            isNotNull,
            reason: fixtures[i]['label'].toString(),
          );
          expect(
            fixtures[i]['teamBId'],
            isNotNull,
            reason: fixtures[i]['label'].toString(),
          );
          score(fixtures[i]);
          result = calculate();
          fixtures = result.fixtures;
        }
        result = calculate();
        expect(result.event['status'], 3);
        expect(result.event['winnerTeamId'], isNotNull);
        expect(result.standings.first['played'], count - 1);
        expect(result.standings.first['netRunRate'], 30);
      },
    );
  }
  test('unscored group match prevents assigning any knockout teams', () {
    final event = <String, dynamic>{
      'id': 't',
      'groupCount': 1,
      'knockoutFormat': 2,
    };
    final members = List<Json>.generate(
      4,
      (i) => {'teamId': 't$i', 'groupNumber': 1},
    );
    final result = calculateEventProgress(
      'Tournament',
      event,
      members,
      buildFixtures('Tournament', event, members),
      [],
      [],
      [],
    );
    expect(
      result.fixtures
          .where((f) => number(f, 'stage') != 0)
          .every((f) => f['teamAId'] == null && f['teamBId'] == null),
      true,
    );
  });
}
