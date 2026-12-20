import 'dart:async';
import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:cric360_flutter/core/api.dart';
import 'package:cric360_flutter/core/app_state.dart';
import 'package:cric360_flutter/core/models.dart';
import 'package:cric360_flutter/core/store.dart';
import 'package:cric360_flutter/core/subscription.dart';

const admin = Session({
  'userId': 'admin',
  'role': 'Admin',
  'leagueId': 'home',
  'token': 'opaque',
});
const expired =
    'phase=Expired;expires=2001-01-01;grace=2001-01-08;trial=2001-01-01';
const renewed =
    'phase=Active;expires=2099-01-01;grace=2099-01-08;trial=2001-01-01';
void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  test('calendar boundaries match MAUI including last grace day and 15 day warning', () {
    final info = SubscriptionInfo.fromHeader(
      'phase=Trial;expires=2026-12-03;grace=2026-12-10;trial=2026-12-03',
    )!;
    expect(info.evaluate(DateTime(2026, 11, 17)).showWarning, false);
    expect(info.evaluate(DateTime(2026, 11, 18)).showWarning, true);
    expect(info.evaluate(DateTime(2026, 12, 3, 23, 59)).phase, 'Trial');
    expect(info.evaluate(DateTime(2026, 12, 4)).phase, 'Grace');
    expect(info.evaluate(DateTime(2026, 12, 10, 23, 59)).isReadOnly, false);
    expect(info.evaluate(DateTime(2026, 12, 11)).isReadOnly, true);
    expect(
      SubscriptionInfo.fromHeader(
        'expires=2026-02-30;grace=2026-03-10;trial=2026-02-30',
      ),
      isNull,
    );
    expect(SubscriptionInfo.fromHeader('phase=Expired'), isNull);
  });
  group('subscription workflow', () {
    late LocalStore store;
    setUp(() async {
      FlutterSecureStorage.setMockInitialValues({});
      store = await LocalStore.open(databasePath: ':memory:');
    });
    tearDown(() async {
      await store.db.close();
    });
    test('expired subscription stops local writes and survives restore, isolated by account/league', () async {
      final api =
          ApiClient(
              client: MockClient(
                (_) async => http.Response(
                  '{}',
                  200,
                  headers: {'x-cric360-subscription': expired},
                ),
              ),
            )
            ..session = admin
            ..leagueId = 'home';
      final state = AppState(store, api);
      await api.request('api/sync/entity-types', sync: true);
      expect(state.canWrite, false);
      await expectLater(
        state.save('api/players', 'Player', {
          'fullName': 'Blocked',
        }, create: true),
        throwsA(isA<ApiFailure>()),
      );
      await state.selectLeague({'id': 'other', 'name': 'Other'});
      expect(state.subscription, isNull);
      await state.selectLeague({'id': 'home', 'name': 'Home'});
      expect(state.subscription!.isReadOnly, true);
      expect(await store.pending(state.scope), isEmpty);
      state.dispose();
      api.close();
    });
    for (final renew in [false, true]) {
      test(
        'expired sync preserves edits, pulls remote data${renew ? ' and sends after renewal' : ''}',
        () async {
          final posts = <Json>[];
          var changeCalls = 0;
          final api =
              ApiClient(
                  client: MockClient((r) async {
                    dynamic body = [];
                    var header = renew && changeCalls > 0 ? renewed : expired;
                    if (r.url.path == '/api/health') body = {};
                    if (r.url.path == '/api/sync/changes') {
                      changeCalls++;
                      if (renew) header = renewed;
                      body = {
                        'throughSequence': 1,
                        'nextSequence': 1,
                        'hasMore': false,
                        'changes': [
                          {
                            'entityType': 'Player',
                            'entityKey': '{"id":"p"}',
                            'payloadJson': '{"id":"p","fullName":"Remote"}',
                            'operation': 'Upsert',
                          },
                          {
                            'entityType': 'Player',
                            'entityKey': '{"id":"q"}',
                            'payloadJson': '{"id":"q","fullName":"Other"}',
                            'operation': 'Upsert',
                          },
                        ],
                      };
                    }
                    if (r.method == 'POST') {
                      posts.add(object(jsonDecode(r.body)));
                      body = {'accepted': true};
                      header = renewed;
                    }
                    return http.Response(
                      jsonEncode(body),
                      200,
                      headers: {'x-cric360-subscription': header},
                    );
                  }),
                )
                ..session = admin
                ..leagueId = 'home';
          final state = AppState(store, api);
          await store.save(state.scope, 'Player', {
            'id': 'p',
            'fullName': 'Local',
          });
          final key = (await store.pending(state.scope)).single['key'];
          await store.setSetting('bootstrapped:${state.scope}', 'true');
          // Cache expiry from a signed-in league call before the sync begins.
          await api.request('api/sync/entity-types', sync: true);
          await state.synchronize();
          expect(changeCalls, 1);
          expect(
            (await store.get(state.scope, 'Player', 'p'))!['fullName'],
            'Local',
          );
          expect(
            (await store.get(state.scope, 'Player', 'q'))!['fullName'],
            'Other',
          );
          expect(posts.length, renew ? 1 : 0);
          if (renew) expect(posts.single['idempotencyKey'], key);
          expect((await store.pending(state.scope)).length, renew ? 0 : 1);
          expect(await store.deferredCount(state.scope), renew ? 0 : 1);
          state.dispose();
          api.close();
        },
      );
    }
    test(
      'nets setup stamps ownership and another device cannot edit or delete',
      () async {
        final api = ApiClient()
          ..session = admin
          ..leagueId = 'home';
        final state = AppState(store, api)..deviceId = 'device-1';
        await state.save('api/nets', 'NetSession', {
          'id': 'n',
          'title': 'Practice',
          'status': 0,
        }, create: true);
        final row = (await store.get(state.scope, 'NetSession', 'n'))!;
        expect(row['startedByUserId'], 'admin');
        expect(row['startedOnDeviceId'], 'device-1');
        state.deviceId = 'device-2';
        await expectLater(
          state.save('api/nets', 'NetSession', row),
          throwsA(isA<ApiFailure>()),
        );
        await expectLater(
          state.remove('api/nets', 'NetSession', row),
          throwsA(isA<ApiFailure>()),
        );
        state.dispose();
        api.close();
      },
    );
    test(
      'logout uses the ending token while a later session is already active',
      () async {
        final received = Completer<String?>();
        final api =
            ApiClient(
                client: MockClient((r) async {
                  received.complete(r.headers['Authorization']);
                  return http.Response('', 204);
                }),
              )
              ..session = admin
              ..leagueId = 'home';
        final state = AppState(store, api);
        await state.logout();
        api.session = const Session({'userId': 'next', 'token': 'next-token'});
        expect(await received.future, 'Bearer opaque');
        expect(api.session!.userId, 'next');
        state.dispose();
        api.close();
      },
    );
  });
  test('stale response cannot force logout of a new session; 429 message remains visible', () async {
    final response = Completer<http.Response>();
    var logouts = 0;
    final api = ApiClient(client: MockClient((_) => response.future))
      ..session = admin
      ..onAccountGone = (_) => logouts++;
    final request = api.request('api/players');
    // Admin's offline guard is exercised by core_test; use sync authorization here.
    await expectLater(request, throwsA(isA<ApiFailure>()));
    final pending = api.request('api/sync/changes', sync: true);
    api.session = const Session({'userId': 'next', 'token': 'new'});
    response.complete(
      http.Response(
        '{"code":"session_expired","message":"Please log in"}',
        401,
      ),
    );
    await expectLater(pending, throwsA(isA<ApiFailure>()));
    expect(logouts, 0);
    api.close();
    final throttled = ApiClient(
      client: MockClient(
        (_) async => http.Response(
          '{"code":"too_many_attempts","message":"Try again in 15 minutes."}',
          429,
        ),
      ),
    );
    await expectLater(
      throttled.request('api/auth/login', method: 'POST'),
      throwsA(
        isA<ApiFailure>().having(
          (e) => e.message,
          'message',
          'Try again in 15 minutes.',
        ),
      ),
    );
    throttled.close();
  });
}
