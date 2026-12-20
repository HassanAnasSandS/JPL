import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:cric360_flutter/core/api.dart';
import 'package:cric360_flutter/core/app_state.dart';
import 'package:cric360_flutter/core/models.dart';
import 'package:cric360_flutter/core/scoring.dart';
import 'package:cric360_flutter/core/store.dart';

const admin = Session({
  'userId': 'admin',
  'username': 'admin',
  'role': 'Admin',
  'token': 'opaque.admin',
  'leagueId': 'home',
});
Json ball({
  int runs = 0,
  int extras = 0,
  int extra = 0,
  bool wicket = false,
  int wicketType = 0,
  String dismissed = 'a',
}) => {
  'batterId': 'a',
  'nonStrikerId': 'b',
  'bowlerId': 'c',
  'runsOffBat': runs,
  'extraRuns': extras,
  'extraType': extra,
  'isLegalDelivery': extra != 1 && extra != 2,
  'isWicket': wicket,
  'wicketType': wicketType,
  'dismissedPlayerId': dismissed,
};
void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  test('role checks isolate league writes and platform administration', () {
    expect(admin.canWrite('home'), isTrue);
    expect(admin.canWrite('away'), isFalse);
    expect(
      const Session({'role': 'SuperAdmin', 'username': 'Someone'}).isPlatform,
      isFalse,
    );
    expect(
      const Session({'role': 'SuperAdmin', 'username': 'HassanAnas'})
          .isPlatform,
      isTrue,
    );
    expect(
      const Session({'role': 'Guest', 'leagueId': 'home'})
          .canViewCatalog('home'),
      isFalse,
    );
  });
  test('extras, overs and bowling wickets match MAUI arithmetic', () {
    final balls = [
      ball(runs: 4),
      ball(extras: 2, extra: 1),
      ball(runs: 2, extras: 1, extra: 2),
      ball(extras: 3, extra: 3),
      ball(wicket: true, wicketType: 4),
      ball(wicket: true, wicketType: 1),
    ];
    final total = InningsTotal.from(balls);
    expect(total.runs, 12);
    expect(total.wickets, 2);
    expect(total.overs, '0.4');
    final bowling = bowlingRows(balls, {'c': 'Bowler'}).single;
    expect(bowling['runsConceded'], 9);
    expect(bowling['wickets'], 1);
    final batting = battingRows(balls, {'a': 'Batter'}).single;
    expect(batting['runs'], 6);
    expect(batting['balls'], 4);
  });
  test('strike rotation handles odd runs, over boundaries and dismissal', () {
    expect(nextStrike(ball(runs: 1), 1), (striker: 'b', nonStriker: 'a'));
    expect(nextStrike(ball(runs: 1), 6), (striker: 'a', nonStriker: 'b'));
    expect(nextStrike(ball(extra: 1, extras: 1), 6), (
      striker: 'a',
      nonStriker: 'b',
    ));
    expect(nextStrike(ball(wicket: true, wicketType: 4, dismissed: 'b'), 1), (
      striker: 'a',
      nonStriker: '',
    ));
  });
  test('Admin pages cannot silently call online APIs', () async {
    var requests = 0;
    final api =
        ApiClient(
            client: MockClient((r) async {
              requests++;
              return http.Response('{}', 200);
            }),
          )
          ..session = admin
          ..leagueId = 'home';
    await expectLater(api.request('api/players'), throwsA(isA<ApiFailure>()));
    expect(requests, 0);
    api.close();
  });
  test(
    'authenticated calls send bearer and league, login sends neither',
    () async {
      final headers = <Map<String, String>>[];
      final api =
          ApiClient(
              client: MockClient((r) async {
                headers.add(r.headers);
                return http.Response('{}', 200);
              }),
            )
            ..session = const Session({'role': 'User', 'token': 'opaque.token'})
            ..leagueId = 'league';
      await api.request('api/players/page');
      await api.request(
        'api/auth/login',
        method: 'POST',
        body: {'username': 'u', 'password': 'p'},
      );
      expect(headers.first['Authorization'], 'Bearer opaque.token');
      expect(headers.first['X-League-Id'], 'league');
      expect(headers.last.containsKey('Authorization'), isFalse);
      api.close();
    },
  );
  group('SQLite isolation and synchronization', () {
    late LocalStore store;
    setUp(() async {
      store = await LocalStore.open(databasePath: ':memory:');
    });
    tearDown(() async {
      await store.db.close();
    });
    test(
      'data, search and pending changes stay account and league scoped',
      () async {
        await store.save('a:league', 'Player', {
          'id': 'p',
          'fullName': '100% Player',
        });
        await store.save('b:league', 'Player', {
          'id': 'p',
          'fullName': 'Other',
        });
        expect(
          (await store.page(
            'a:league',
            'Player',
            q: '%',
          )).items.single['fullName'],
          '100% Player',
        );
        expect((await store.page('a:other', 'Player')).items, isEmpty);
        expect((await store.pending('b:league')).length, 1);
      },
    );
    test('batch failure rolls back entities and outbox together', () async {
      await expectLater(
        store.saveBatch('s', [
          (
            type: 'Player',
            data: {'id': 'p', 'fullName': 'Player'},
            delete: false,
          ),
          (type: 'Player', data: {'fullName': 'Invalid'}, delete: false),
        ]),
        throwsStateError,
      );
      expect(await store.get('s', 'Player', 'p'), isNull);
      expect(await store.pending('s'), isEmpty);
    });
    test('pull keys decode and remote edits defer durably without replacing local edits', () async {
      final remote = {
        'entityType': 'Player',
        'entityKey': '{"id":"p"}',
        'operation': 'Upsert',
        'payloadJson': '{"id":"p","fullName":"Server"}',
      };
      await store.applyRows('s', [remote], cursorKey: 'c', cursor: '1');
      expect((await store.get('s', 'Player', 'p'))!['fullName'], 'Server');
      await store.save('s', 'Player', {'id': 'p', 'fullName': 'Local'});
      await store.applyRows('s', [remote], cursorKey: 'c', cursor: '2');
      expect(await store.setting('c'), '2');
      expect(await store.deferredCount('s'), 1);
      await store.replayDeferred('s');
      expect((await store.get('s', 'Player', 'p'))!['fullName'], 'Local');
      await store.acknowledge('s', (await store.pending('s')).single);
      await store.replayDeferred('s');
      expect(await store.deferredCount('s'), 0);
      expect((await store.get('s', 'Player', 'p'))!['fullName'], 'Local');
    });
    test(
      'sync conflict keeps the same idempotency key and does not pull',
      () async {
        await store.save('admin:home', 'Player', {
          'id': 'p',
          'fullName': 'Local',
        });
        final original = (await store.pending('admin:home')).single['key'];
        final paths = <String>[];
        final api =
            ApiClient(
                client: MockClient((r) async {
                  paths.add(r.url.path);
                  if (r.url.path == '/api/health') {
                    return http.Response('{}', 200);
                  }
                  return http.Response('{"message":"Changed on server"}', 409);
                }),
              )
              ..session = admin
              ..leagueId = 'home';
        final state = AppState(store, api);
        await expectLater(state.synchronize(), throwsA(isA<ApiFailure>()));
        expect((await store.pending('admin:home')).single['key'], original);
        expect(paths, ['/api/health', '/api/sync']);
        expect(state.syncing, isFalse);
        api.close();
        state.dispose();
      },
    );
    test(
      'bootstrap captures watermark and replays changes after snapshot',
      () async {
        var changes = 0;
        final cursors = <String?>[];
        final api =
            ApiClient(
                client: MockClient((r) async {
                  dynamic body = {};
                  if (r.url.path == '/api/sync/entity-types') body = ['Player'];
                  if (r.url.path == '/api/sync/snapshot') {
                    body = {
                      'rows': [
                        {
                          'entityType': 'Player',
                          'entityKey': '{"id":"p"}',
                          'operation': 'Upsert',
                          'payloadJson': '{"id":"p","fullName":"Snapshot"}',
                        },
                      ],
                      'hasMore': false,
                    };
                  }
                  if (r.url.path == '/api/sync/changes') {
                    cursors.add(r.url.queryParameters['afterSequence']);
                    changes++;
                    body = changes == 1
                        ? {
                            'throughSequence': 10,
                            'nextSequence': 1,
                            'changes': [],
                            'hasMore': false,
                          }
                        : {
                            'throughSequence': 11,
                            'nextSequence': 11,
                            'hasMore': false,
                            'changes': [
                              {
                                'entityType': 'Player',
                                'entityKey': '{"id":"p"}',
                                'operation': 'Upsert',
                                'payloadJson': '{"id":"p","fullName":"Changed during snapshot"}',
                              },
                            ],
                          };
                  }
                  if (r.url.path.startsWith('/api/stats/') ||
                      r.url.path == '/api/hall-of-fame') {
                    body = [];
                  }
                  return http.Response(jsonEncode(body), 200);
                }),
              )
              ..session = admin
              ..leagueId = 'home';
        final state = AppState(store, api);
        await state.synchronize();
        expect(cursors, ['0', '10']);
        expect(await store.setting('cursor:admin:home'), '11');
        expect(
          (await store.get('admin:home', 'Player', 'p'))!['fullName'],
          'Changed during snapshot',
        );
        api.close();
        state.dispose();
      },
    );
  });
}
