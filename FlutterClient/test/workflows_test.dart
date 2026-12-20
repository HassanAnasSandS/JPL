import 'dart:async';
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:cric360_flutter/core/api.dart';
import 'package:cric360_flutter/core/app_state.dart';
import 'package:cric360_flutter/core/models.dart';
import 'package:cric360_flutter/core/scoring.dart';
import 'package:cric360_flutter/core/store.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  test('request timeout covers waiting for response headers', () async {
    final response = Completer<http.Response>();
    final api = ApiClient(
      client: MockClient((_) => response.future),
      requestTimeout: const Duration(milliseconds: 20),
    );
    await expectLater(
      api.request('api/health'),
      throwsA(
        isA<ApiFailure>().having(
          (e) => e.message,
          'message',
          contains('too long'),
        ),
      ),
    );
    response.complete(http.Response('{}', 200));
    api.close();
  });
  test('wide penalty does not change strike, additional running does', () {
    Json wide(int total) => {
      'batterId': 'a',
      'nonStrikerId': 'b',
      'extraType': 1,
      'extraRuns': total,
      'isLegalDelivery': false,
    };
    expect(nextStrike(wide(1), 6), (striker: 'a', nonStriker: 'b'));
    expect(nextStrike(wide(2), 6), (striker: 'b', nonStriker: 'a'));
    expect(
      nextStrike({
        'batterId': 'a',
        'nonStrikerId': 'a',
        'runsOffBat': 1,
        'isLegalDelivery': true,
      }, 6),
      (striker: 'a', nonStriker: 'a'),
    );
  });
  test(
    'double innings target includes previous team totals and follow-on lead',
    () {
      final innings = <Json>[
        {
          'id': 'i1',
          'inningsNumber': 1,
          'battingTeamId': 'a',
          'bowlingTeamId': 'b',
          'isCompleted': true,
        },
        {
          'id': 'i2',
          'inningsNumber': 2,
          'battingTeamId': 'b',
          'bowlingTeamId': 'a',
          'isCompleted': true,
        },
        {
          'id': 'i3',
          'inningsNumber': 3,
          'battingTeamId': 'a',
          'bowlingTeamId': 'b',
          'isCompleted': true,
        },
        {
          'id': 'i4',
          'inningsNumber': 4,
          'battingTeamId': 'b',
          'bowlingTeamId': 'a',
        },
      ];
      final balls = <Json>[
        {'inningsId': 'i1', 'runsOffBat': 60},
        {'inningsId': 'i2', 'runsOffBat': 40},
        {'inningsId': 'i3', 'runsOffBat': 50},
      ];
      expect(chaseTarget({'format': 1}, innings, balls), 71);
      expect(
        followOnAvailable({'format': 1}, innings.take(2).toList(), balls),
        isTrue,
      );
    },
  );
  group('workflow persistence', () {
    late LocalStore store;
    late ApiClient api;
    late AppState state;
    setUp(() async {
      store = await LocalStore.open(databasePath: ':memory:');
      api = ApiClient()
        ..session = const Session({
          'userId': 'admin',
          'role': 'Admin',
          'leagueId': 'home',
        })
        ..leagueId = 'home';
      state = AppState(store, api);
    });
    tearDown(() async {
      state.dispose();
      api.close();
      await store.db.close();
    });
    test(
      'expense saves parent and contribution and preserves creator',
      () async {
        await state.save('api/expenses', 'Expense', {
          'id': 'expense',
          'name': 'Balls',
          'amount': 500,
          'purchasedByPlayerId': 'p',
          'contributions': [
            {'playerId': 'p', 'amount': 500, 'status': 'Paid'},
          ],
        }, create: true);
        final expense = await state.detail(
          'api/expenses',
          'Expense',
          'expense',
        );
        expect(expense['createdByUserId'], 'admin');
        expect(objects(expense['contributions']).single['amount'], 500);
        expect((await store.pending(state.scope)).map((r) => r['type']), [
          'Expense',
          'ExpenseContribution',
        ]);
        expect(
          await store.references(state.scope, 'p'),
          containsAll(['Expense', 'ExpenseContribution']),
        );
        await expectLater(
          state.save('api/expenses', 'Expense', {
            'id': 'foreign',
            'createdByUserId': 'other',
            'name': 'No',
          }),
          throwsA(isA<ApiFailure>()),
        );
      },
    );
    test(
      'roster snapshot preserves playing players and captain identity',
      () async {
        await store.save(state.scope, 'Player', {
          'id': 'p1',
          'fullName': 'One',
        });
        await store.save(state.scope, 'Player', {
          'id': 'p2',
          'fullName': 'Two',
        });
        await store.save(state.scope, 'Team', {
          'id': 'a',
          'name': 'A',
          'playerIds': ['p1'],
          'playingPlayerIds': ['p1'],
          'captainPlayerId': 'p1',
        });
        await store.save(state.scope, 'Team', {
          'id': 'b',
          'name': 'B',
          'playerIds': ['p2'],
          'playingPlayerIds': ['p2'],
        });
        final snapshot = object(
          jsonDecode(
            await state.captureRoster({'teamAId': 'a', 'teamBId': 'b'}),
          ),
        );
        expect(objects(snapshot['teamAPlayers']).single['isCaptain'], isTrue);
        expect(snapshot['teamBName'], 'B');
      },
    );
    test('manual sync leaves unfinished scoring queued', () async {
      await store.save(state.scope, 'Match', {'id': 'm', 'status': 1});
      final pushes = <String>[];
      final client =
          ApiClient(
              client: MockClient((r) async {
                if (r.method == 'POST') pushes.add(r.url.path);
                dynamic data = [];
                if (r.url.path == '/api/health') data = {};
                if (r.url.path == '/api/sync/changes') {
                  data = {
                    'throughSequence': 0,
                    'nextSequence': 0,
                    'hasMore': false,
                    'changes': [],
                  };
                }
                return http.Response(jsonEncode(data), 200);
              }),
            )
            ..session = api.session
            ..leagueId = 'home';
      final syncState = AppState(store, client);
      await syncState.synchronize();
      expect(pushes, isEmpty);
      expect((await store.pending(state.scope)).length, 1);
      syncState.dispose();
      client.close();
    });
  });
}
