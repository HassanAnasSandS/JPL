import 'dart:async';
import 'dart:convert';

import 'package:flutter/foundation.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'api.dart';
import 'models.dart';
import 'store.dart';
import 'events.dart';
import 'event_progress.dart';
import 'subscription.dart';
import 'auction_notes.dart';

class Relation {
  const Relation(this.field, this.type, this.foreignKey);
  final String field, type, foreignKey;
}

const relations = <String, List<Relation>>{
  'Expense': [Relation('contributions', 'ExpenseContribution', 'expenseId')],
  'VenueBooking': [
    Relation('participants', 'VenueBookingParticipant', 'venueBookingId'),
  ],
  'Auction': [
    Relation('captains', 'AuctionCaptain', 'auctionId'),
    Relation('lots', 'AuctionLot', 'auctionId'),
  ],
  'Tournament': [
    Relation('teams', 'TournamentTeam', 'tournamentId'),
    Relation('fixtures', 'TournamentFixture', 'tournamentId'),
  ],
  'Series': [Relation('fixtures', 'SeriesFixture', 'seriesId')],
};

class AppState extends ChangeNotifier {
  AppState(this.store, this.api) {
    api.onSubscription = _updateSubscription;
    api.onDataChanged = markDataChanged;
    api.onAccountGone = (message) {
      notice = message;
      _accountGone = true;
      if (!syncing) unawaited(logout(revoke: false));
    };
  }
  final LocalStore store;
  final ApiClient api;
  final FlutterSecureStorage _secure = const FlutterSecureStorage();
  Session? get session => api.session;
  String? get leagueId => api.leagueId;
  String leagueName = '';
  String deviceId = '';
  String? notice;
  bool syncing = false;
  bool _accountGone = false;
  String syncProgress = '';
  int dataVersion = 0;
  final Map<String, SubscriptionInfo> _subscriptions = {};
  SubscriptionStatus? get subscription =>
      session == null ? null : _subscriptions[scope]?.evaluate();
  String get scope => '${session!.userId}:${leagueId ?? 'platform'}';
  bool get canWrite =>
      !syncing &&
      session?.canWrite(leagueId) == true &&
      subscription?.isReadOnly != true;
  bool get local => session?.isAdmin == true;

  void markDataChanged() {
    dataVersion++;
    notifyListeners();
  }

  Future<void> _updateSubscription(
    String userId,
    String league,
    SubscriptionInfo info,
  ) async {
    final key = '$userId:$league';
    if (jsonEncode(_subscriptions[key]?.toJson()) ==
        jsonEncode(info.toJson())) {
      return;
    }
    _subscriptions[key] = info;
    await store.setSetting('subscription:$key', jsonEncode(info.toJson()));
    if (session?.userId == userId && leagueId == league) markDataChanged();
  }

  Future<void> _loadSubscription() async {
    final cached = await store.setting('subscription:$scope');
    if (cached == null) return;
    try {
      final info = SubscriptionInfo.fromJson(object(jsonDecode(cached)));
      if (info != null) _subscriptions[scope] = info;
    } on FormatException {
      /* Older/malformed cache is treated as unknown. */
    }
  }

  void ensureCanWrite() {
    if (canWrite) return;
    if (session?.canWrite(leagueId) == true &&
        subscription?.isReadOnly == true) {
      throw ApiFailure(subscription!.message);
    }
    throw const ApiFailure(
      'Only your home league can be edited, while sync is idle.',
    );
  }

  Future<void> restore() async {
    deviceId = await store.setting('device') ?? uuid.v4();
    await store.setSetting('device', deviceId);
    final saved = await _secure.read(key: 'session');
    if (saved != null) {
      try {
        api.session = Session(object(jsonDecode(saved)));
      } on FormatException {
        await _secure.delete(key: 'session');
      }
    }
    if (session != null) await _restoreLeague();
  }

  Future<void> login(String username, String password) async {
    final data = object(
      await api.request(
        'api/auth/login',
        method: 'POST',
        body: {'username': username.trim(), 'password': password},
      ),
    );
    final next = Session(data);
    if (next.token.isEmpty || next.userId.isEmpty) {
      throw const ApiFailure('The server returned an incomplete login.');
    }
    await _secure.write(key: 'session', value: jsonEncode(data));
    api.session = next;
    _accountGone = false;
    notice = null;
    await _restoreLeague();
    if (next.homeLeague != null && data['subscription'] is Map) {
      final info = SubscriptionInfo.fromJson(object(data['subscription']));
      if (info != null) {
        await _updateSubscription(next.userId, next.homeLeague!, info);
      }
    }
    markDataChanged();
  }

  Future<void> _restoreLeague() async {
    api.leagueId = session!.homeLeague;
    leagueName = textOf(session!.data, 'leagueName');
    final saved = await store.setting('league:${session!.userId}');
    if (saved != null) {
      final value = object(jsonDecode(saved));
      api.leagueId = value['id'] as String?;
      leagueName = textOf(value, 'name');
    }
    await _loadSubscription();
  }

  Future<void> selectLeague(Json league) async {
    if (syncing) throw const ApiFailure('Wait for synchronization to finish.');
    api.leagueId = textOf(league, 'id');
    leagueName = textOf(league, 'name');
    await store.setSetting(
      'league:${session!.userId}',
      jsonEncode({'id': leagueId, 'name': leagueName}),
    );
    await _loadSubscription();
    markDataChanged();
  }

  Future<void> logout({bool revoke = true}) async {
    if (syncing) throw const ApiFailure('Wait for synchronization to finish.');
    final endingToken = session?.token;
    await _secure.delete(key: 'session');
    api.session = null;
    api.leagueId = null;
    leagueName = '';
    markDataChanged();
    if (revoke && endingToken != null) {
      unawaited(api.revokeSession(endingToken));
    }
  }

  Future<PageResult> page(
    String endpoint,
    String type, {
    int skip = 0,
    String q = '',
    Json? filters,
  }) async {
    if (local) {
      if (endpoint.startsWith('api/stats/') || endpoint == 'api/hall-of-fame') {
        final cached = await store.setting('report:$scope:$endpoint');
        if (cached == null) {
          throw const ApiFailure(
            'This report has not been downloaded. Run Sync to make it available offline.',
          );
        }
        final bundle = jsonDecode(cached);
        dynamic rows = bundle;
        final category = textOf(filters ?? {}, 'category');
        if (endpoint == 'api/stats/rankings') {
          rows =
              bundle[{'allrounder': 'allRounder'}.containsKey(category)
                  ? 'allRounder'
                  : category.isEmpty
                  ? 'batting'
                  : category];
        } else if (endpoint == 'api/hall-of-fame') {
          rows =
              bundle[const {
                    'captain': 'captainTrophies',
                    'tourchamp': 'tournamentChampionTrophies',
                    'serieschamp': 'seriesChampionTrophies',
                    'potour': 'playerOfTheTournament',
                    'poseries': 'playerOfTheSeries',
                    'bestbat': 'bestBatsman',
                    'bestbowl': 'bestBowler',
                    'bestfield': 'bestFielder',
                  }[category] ??
                  'playerOfTheMatch'];
        }
        final filtered = objects(rows)
            .where(
              (r) => (r['playerName'] ?? r['name'] ?? r['teamName'] ?? '')
                  .toString()
                  .toLowerCase()
                  .contains(q.toLowerCase()),
            )
            .toList();
        return PageResult(
          filtered.skip(skip).take(30).toList(),
          filtered.length,
        );
      }
      return store.page(scope, type, skip: skip, q: q);
    }
    return PageResult.fromJson(
      await api.request(
        '$endpoint/page',
        query: {
          'skip': skip,
          'take': 30,
          if (q.isNotEmpty) 'q': q,
          ...?filters,
        },
      ),
    );
  }

  Future<List<Json>> lookup(String endpoint, String type) async {
    if (local) return store.all(scope, type);
    final rows = <Json>[];
    while (true) {
      final page = await this.page(endpoint, type, skip: rows.length);
      rows.addAll(page.items);
      if (page.items.isEmpty || rows.length >= page.total) return rows;
    }
  }

  Future<Json> detail(String endpoint, String type, String id) async {
    if (local) {
      final progress = ['Tournament', 'Series'].contains(type)
          ? await refreshEvent(type, id)
          : null;
      final row = await store.get(scope, type, id) ?? <String, dynamic>{};
      for (final relation in relations[type] ?? <Relation>[]) {
        row[relation.field] = await store.related(
          scope,
          relation.type,
          relation.foreignKey,
          id,
        );
        for (final child in row[relation.field] as List<Json>) {
          if (child['playerId'] != null) {
            final player = await store.get(scope, 'Player', child['playerId']);
            child['playerName'] = player?['fullName'] ?? 'Player';
          }
          if (child['teamId'] != null) {
            final team = await store.get(scope, 'Team', child['teamId']);
            child['teamName'] = team?['name'] ?? 'Team';
          }
          for (final side in ['A', 'B']) {
            if (child['team${side}Id'] != null) {
              final team = await store.get(
                scope,
                'Team',
                child['team${side}Id'],
              );
              child['team${side}Name'] = team?['name'] ?? 'Team $side';
            }
          }
        }
      }
      if (progress != null) {
        row['standings'] = progress.standings;
        for (final standing in progress.standings) {
          final team = await store.get(
            scope,
            'Team',
            textOf(standing, 'teamId'),
          );
          standing['teamName'] = team?['name'] ?? 'Team';
        }
        if (row['winnerTeamId'] != null) {
          row['winnerTeamName'] = (await store.get(
            scope,
            'Team',
            row['winnerTeamId'],
          ))?['name'];
        }
      }
      return row;
    }
    return object(await api.request('$endpoint/$id'));
  }

  Future<void> save(
    String endpoint,
    String type,
    Json data, {
    bool create = false,
  }) async {
    if (local) {
      ensureCanWrite();
      final now = DateTime.now().toIso8601String();
      if (['Match', 'NetSession'].contains(type) && !create) {
        final existing = await store.get(scope, type, textOf(data, 'id'));
        if (existing != null) {
          _ensureMatchOwner(existing);
          if (number(existing, 'status') != 0 && type == 'Match' ||
              number(existing, 'status') >= 2) {
            throw const ApiFailure(
              'Match setup cannot be changed after scoring has started.',
            );
          }
        }
      }
      final row = {
        ...data,
        'id': data['id'] ?? uuid.v4(),
        'leagueId': leagueId,
        'version': number(data, 'version') + 1,
        'updatedAtUtc': now,
        'createdAtUtc': data['createdAtUtc'] ?? now,
        'isDeleted': false,
      };
      if (type == 'NetSession') {
        row['startedByUserId'] = session!.userId;
        row['startedOnDeviceId'] = deviceId;
      }
      if (type == 'Format') {
        row['kind'] = row.remove('format') ?? row['kind'] ?? 0;
      }
      if (['Expense', 'VenueBooking'].contains(type)) {
        if (row['createdByUserId'] != null &&
            row['createdByUserId'] != session!.userId) {
          throw const ApiFailure('Only the creator can edit this record.');
        }
        row['createdByUserId'] ??= session!.userId;
      }
      if (['Tournament', 'Series'].contains(type)) {
        if (number(row, 'status') != 0) {
          throw const ApiFailure('Only draft events can be edited.');
        }
        row['status'] ??= 0;
      }
      final changes = <({String type, Json data, bool delete})>[];
      for (final relation in relations[type] ?? <Relation>[]) {
        if (!row.containsKey(relation.field)) continue;
        final children = objects(row.remove(relation.field));
        final existing = await store.related(
          scope,
          relation.type,
          relation.foreignKey,
          row['id'] as String,
        );
        final next = children
            .map(
              (child) => <String, dynamic>{
                ...child,
                'leagueId': leagueId,
                relation.foreignKey: row['id'],
                if (!compositeKeys.containsKey(relation.type))
                  'id': child['id'] ?? uuid.v4(),
              },
            )
            .toList();
        final keys = next.map((r) => recordKey(relation.type, r)).toSet();
        for (final old in existing) {
          if (!keys.contains(recordKey(relation.type, old))) {
            changes.add((type: relation.type, data: old, delete: true));
          }
        }
        for (final child in next) {
          changes.add((type: relation.type, data: child, delete: false));
        }
      }
      changes.insert(0, (type: type, data: row, delete: false));
      await store.saveBatch(scope, changes);
    } else {
      if (session?.isPlatform != true || !['User', 'League'].contains(type)) {
        throw const ApiFailure(
          'You do not have permission to edit this record.',
        );
      }
      final path = type == 'League' ? 'api/leagues' : endpoint;
      await api.request(
        create ? path : '$path/${data['id']}',
        method: create ? 'POST' : 'PUT',
        body: data,
      );
    }
    markDataChanged();
  }

  Future<void> remove(String endpoint, String type, Json data) async {
    if (local) {
      ensureCanWrite();
      if (type == 'Auction') {
        final notes = AuctionNotes(textOf(data, 'notes'));
        if (notes.manuallyCompleted) {
          throw const ApiFailure('A completed auction cannot be deleted.');
        }
        if (!notes.ownedBy(session!.userId)) {
          throw const ApiFailure('Only the creator may delete this auction.');
        }
      }
      if (['Match', 'NetSession'].contains(type)) _ensureMatchOwner(data);
      if (['Expense', 'VenueBooking'].contains(type) &&
          data['createdByUserId'] != null &&
          data['createdByUserId'] != session!.userId) {
        throw const ApiFailure('Only the creator can delete this record.');
      }
      if (['Match', 'NetSession'].contains(type) &&
          number(data, 'status') != 0) {
        throw const ApiFailure(
          'A scored match or session cannot be deleted from this screen.',
        );
      }
      final references = await store.references(scope, textOf(data, 'id'));
      if (references.isNotEmpty) {
        throw ApiFailure(
          'This record is in use by ${references.join(', ')}. Remove its references first.',
        );
      }
      await store.save(scope, type, {
        ...data,
        'version': number(data, 'version') + 1,
      }, delete: true);
    } else {
      if (session?.isPlatform != true || !['User', 'League'].contains(type)) {
        throw const ApiFailure(
          'You do not have permission to delete this record.',
        );
      }
      await api.request(
        '${type == 'League' ? 'api/leagues' : endpoint}/${data['id']}',
        method: 'DELETE',
      );
    }
    markDataChanged();
  }

  void _ensureMatchOwner(Json row) {
    if (row['startedByUserId'] != null &&
        row['startedByUserId'] != session!.userId) {
      throw const ApiFailure(
        'Only the admin who started this match may edit it.',
      );
    }
    if (row['startedOnDeviceId'] != null &&
        row['startedOnDeviceId'] != deviceId) {
      throw const ApiFailure(
        'Edit this match on the device where it was started.',
      );
    }
  }

  Future<void> completeAuction(String id) async {
    ensureCanWrite();
    final auction = await store.get(scope, 'Auction', id);
    if (auction == null) throw const ApiFailure('Auction not found.');
    final notes = AuctionNotes(textOf(auction, 'notes'));
    if (!notes.ownedBy(session!.userId)) {
      throw const ApiFailure('Only the creator may complete this auction.');
    }
    if (notes.manuallyCompleted) return;
    await store.save(scope, 'Auction', {
      ...auction,
      'notes': notes.complete(),
      'version': number(auction, 'version') + 1,
      'updatedAtUtc': DateTime.now().toIso8601String(),
    });
    markDataChanged();
  }

  Future<String> captureRoster(Json match) async {
    final players = await store.all(scope, 'Player');
    final payload = <String, dynamic>{};
    for (final side in ['A', 'B']) {
      final teamId = textOf(match, 'team${side}Id');
      final team = await store.get(scope, 'Team', teamId);
      if (team == null) {
        throw const ApiFailure('A selected team is unavailable.');
      }
      final links = await store.related(scope, 'TeamPlayer', 'teamId', teamId);
      final squad = List<String>.from(
        team['playerIds'] as List? ?? links.map((l) => l['playerId']).toList(),
      );
      var playing = List<String>.from(
        team['playingPlayerIds'] as List? ??
            links
                .where((l) => l['isPlaying'] == true)
                .map((l) => l['playerId'])
                .toList(),
      );
      if (playing.isEmpty) playing = squad;
      List<Json> named(bool substitute) => players
          .where(
            (p) =>
                squad.contains(p['id']) &&
                (substitute
                    ? !playing.contains(p['id'])
                    : playing.contains(p['id'])),
          )
          .map(
            (p) => <String, dynamic>{
              'id': p['id'],
              'fullName': p['fullName'],
              'isCaptain': p['id'] == team['captainPlayerId'],
              'isSubstitute': substitute,
            },
          )
          .toList();
      payload.addAll({
        'team${side}Id': teamId,
        'team${side}Name': team['name'],
        'team${side}CaptainId': team['captainPlayerId'],
        'team${side}Players': named(false),
        'team${side}Substitutes': named(true),
      });
    }
    return jsonEncode(payload);
  }

  Future<void> generateFixtures(String type, String id) async {
    if (!canWrite) {
      throw const ApiFailure(
        'Only the home League Admin can schedule fixtures.',
      );
    }
    final event = await store.get(scope, type, id);
    if (event == null || number(event, 'status') != 0) {
      throw const ApiFailure('Only draft events can be scheduled.');
    }
    final existing = await store.related(
      scope,
      '${type}Fixture',
      type == 'Series' ? 'seriesId' : 'tournamentId',
      id,
    );
    if (existing.isNotEmpty) {
      throw const ApiFailure('Fixtures already exist for this event.');
    }
    final members = type == 'Tournament'
        ? await store.related(scope, 'TournamentTeam', 'tournamentId', id)
        : <Json>[];
    final fixtures = buildFixtures(type, event, members);
    await store.saveBatch(scope, [
      (
        type: type,
        data: {
          ...event,
          'status': 1,
          'version': number(event, 'version') + 1,
          'updatedAtUtc': DateTime.now().toIso8601String(),
        },
        delete: false,
      ),
      ...fixtures.map((f) => (type: '${type}Fixture', data: f, delete: false)),
    ]);
    notifyListeners();
  }

  Future<Json> createFixtureMatch(
    String type,
    String eventId,
    Json fixture,
  ) async {
    if (!canWrite) {
      throw const ApiFailure('Only the home League Admin can start a fixture.');
    }
    await refreshEvent(type, eventId);
    final current = await store.get(
      scope,
      '${type}Fixture',
      textOf(fixture, 'id'),
    );
    final event = await store.get(scope, type, eventId);
    if (current == null || event == null) {
      throw const ApiFailure('Fixture not found.');
    }
    if (current['matchId'] != null) {
      final match = await store.get(scope, 'Match', current['matchId']);
      if (match != null) return match;
    }
    if (![1, 2].contains(number(event, 'status'))) {
      throw const ApiFailure(
        'This event is not available for starting a fixture.',
      );
    }
    final activeMatches = (await store.all(
      scope,
      'Match',
    )).where((m) => number(m, 'status') < 2);
    if (activeMatches.isNotEmpty) {
      throw const ApiFailure(
        'Complete the active league match before starting another fixture.',
      );
    }
    if (current['teamAId'] == null || current['teamBId'] == null) {
      throw const ApiFailure('The qualifying teams have not been decided yet.');
    }
    final teamA = await store.get(scope, 'Team', current['teamAId']),
        teamB = await store.get(scope, 'Team', current['teamBId']);
    if (teamA == null || teamB == null) {
      throw const ApiFailure('The fixture teams are unavailable.');
    }
    final venue = await store.get(scope, 'Venue', textOf(event, 'venueId'));
    final now = DateTime.now().toIso8601String();
    final match = <String, dynamic>{
      'id': uuid.v4(),
      'leagueId': leagueId,
      'title': '${event['name']} · ${current['label']}',
      'teamAId': teamA['id'],
      'teamBId': teamB['id'],
      'teamACaptainId': teamA['captainPlayerId'],
      'teamBCaptainId': teamB['captainPlayerId'],
      'status': 0,
      'matchDateUtc': now,
      'createdAtUtc': now,
      'updatedAtUtc': now,
      'version': 1,
      'isDeleted': false,
      'venue': venue?['name'],
      'isLiveTelecast': false,
      'tossWinnerTeamId': null,
      'tossWinnerBatsFirst': true,
      for (final key in [
        'formatId',
        'format',
        'oversMode',
        'oversLimit',
        'lastBatsmanCanBatAsSingleWicket',
        'bowlerMaxOvers',
      ])
        key:
            event[key] ??
            (key == 'formatId'
                ? null
                : key == 'lastBatsmanCanBatAsSingleWicket'
                ? false
                : 0),
      type == 'Series' ? 'seriesId' : 'tournamentId': eventId,
      type == 'Series' ? 'seriesFixtureId' : 'tournamentFixtureId':
          current['id'],
    };
    await store.saveBatch(scope, [
      (type: 'Match', data: match, delete: false),
      (
        type: '${type}Fixture',
        data: {...current, 'matchId': match['id']},
        delete: false,
      ),
      (
        type: type,
        data: {
          ...event,
          'status': 2,
          'version': number(event, 'version') + 1,
          'updatedAtUtc': now,
        },
        delete: false,
      ),
    ]);
    notifyListeners();
    return match;
  }

  Future<EventProgress?> refreshEvent(String type, String id) async {
    final event = await store.get(scope, type, id);
    if (event == null) return null;
    final key = type == 'Series' ? 'seriesId' : 'tournamentId';
    final fixtures = await store.related(scope, '${type}Fixture', key, id);
    final matches = await store.related(scope, 'Match', key, id);
    final innings = <Json>[], balls = <Json>[];
    for (final m in matches) {
      innings.addAll(
        await store.related(scope, 'Innings', 'matchId', textOf(m, 'id')),
      );
      balls.addAll(
        await store.related(scope, 'Delivery', 'matchId', textOf(m, 'id')),
      );
    }
    final members = type == 'Series'
        ? <Json>[]
        : await store.related(scope, 'TournamentTeam', key, id);
    final progress = calculateEventProgress(
      type,
      event,
      members,
      fixtures,
      matches,
      innings,
      balls,
    );
    if (session?.canWrite(leagueId) == true &&
        subscription?.isReadOnly != true) {
      final changes = <({String type, Json data, bool delete})>[];
      if (jsonEncode(event) != jsonEncode(progress.event)) {
        changes.add((
          type: type,
          data: {
            ...progress.event,
            'version': number(event, 'version') + 1,
            'updatedAtUtc': DateTime.now().toIso8601String(),
          },
          delete: false,
        ));
      }
      for (final f in progress.fixtures) {
        final old = fixtures.firstWhere((v) => v['id'] == f['id']);
        if (old['teamAId'] != f['teamAId'] || old['teamBId'] != f['teamBId']) {
          changes.add((type: '${type}Fixture', data: f, delete: false));
        }
      }
      if (changes.isNotEmpty) await store.saveBatch(scope, changes);
    }
    return progress;
  }

  Future<bool> _eligibleForSync(String syncScope, Json queued) async {
    final type = textOf(queued, 'type'),
        payload = object(jsonDecode(textOf(queued, 'payload')));
    if (['NetSession', 'NetDelivery'].contains(type)) {
      final parent = await store.get(
        syncScope,
        'NetSession',
        textOf(payload, type == 'NetSession' ? 'id' : 'sessionId'),
      );
      return parent != null && number(parent, 'status') == 2;
    }
    if (!['Match', 'Innings', 'Delivery'].contains(type)) return true;
    final match = await store.get(
      syncScope,
      'Match',
      textOf(payload, type == 'Match' ? 'id' : 'matchId'),
    );
    if (match == null || number(match, 'status') != 2) return false;
    for (final eventType in ['Tournament', 'Series']) {
      final key = eventType == 'Tournament' ? 'tournamentId' : 'seriesId';
      if (match[key] != null) {
        final event = await store.get(syncScope, eventType, match[key]);
        if (event == null || number(event, 'status') != 3) return false;
      }
    }
    return true;
  }

  /// Stops at the first failed push. Never acknowledges a failed/conflicted item.
  /// Snapshot starts from a captured change watermark, then replays newer changes.
  Future<void> synchronize() async {
    if (syncing) return;
    if (session?.canWrite(leagueId) != true) {
      throw const ApiFailure('Only the home League Admin can synchronize.');
    }
    final syncScope = scope;
    syncing = true;
    notifyListeners();
    try {
      await api.request('api/health', sync: true);
      for (final type in ['Tournament', 'Series']) {
        for (final event in await store.all(syncScope, type)) {
          if ([1, 2].contains(number(event, 'status'))) {
            await refreshEvent(type, textOf(event, 'id'));
          }
        }
      }
      var uploaded = 0;
      var pushPaused = subscription?.isReadOnly == true;
      Future<void> push() async {
        if (subscription?.isReadOnly == true) {
          pushPaused = true;
          return;
        }
        final pending = <Json>[];
        for (final row in await store.pending(syncScope)) {
          if (await _eligibleForSync(syncScope, row)) pending.add(row);
        }
        for (var index = 0; index < pending.length; index++) {
          if (subscription?.isReadOnly == true) {
            pushPaused = true;
            break;
          }
          final row = pending[index];
          syncProgress = 'Uploading ${index + 1} / ${pending.length}';
          notifyListeners();
          try {
            final reply = object(
              await api.request(
                'api/sync',
                method: 'POST',
                sync: true,
                body: {
                  'idempotencyKey': row['key'],
                  'entityType': row['type'],
                  'entityId': syncEntityId(
                    textOf(row, 'type'),
                    object(jsonDecode(textOf(row, 'payload'))),
                  ),
                  'operation': row['operation'],
                  'payloadJson': row['payload'],
                  'basePayloadJson': row['base'],
                },
              ),
            );
            if (reply['accepted'] != true) {
              throw ApiFailure(
                textOf(
                  reply,
                  'message',
                  'The server did not accept this change.',
                ),
              );
            }
            await store.acknowledge(syncScope, row);
            uploaded++;
          } catch (error) {
            if (isSubscriptionFailure(error)) {
              pushPaused = true;
              await store.log(
                syncScope,
                'Subscription expired. Pending changes retained; continuing download.',
              );
              break;
            }
            await store.db.update(
              'outbox',
              {'error': error.toString()},
              where: 'key=? AND scope=?',
              whereArgs: [row['key'], syncScope],
            );
            rethrow;
          }
        }
      }

      await push();
      final cursorKey = 'cursor:$syncScope';
      var after = int.tryParse(await store.setting(cursorKey) ?? '0') ?? 0;
      if (await store.setting('bootstrapped:$syncScope') != 'true') {
        final watermark = object(
          await api.request(
            'api/sync/changes',
            sync: true,
            query: {'afterSequence': 0, 'take': 1},
          ),
        );
        after = number(watermark, 'throughSequence');
        final types =
            await api.request('api/sync/entity-types', sync: true) as List;
        for (final type in types) {
          String? cursor;
          do {
            syncProgress = 'Downloading $type';
            notifyListeners();
            final page = object(
              await api.request(
                'api/sync/snapshot',
                sync: true,
                query: {'entityType': type, 'take': 200, 'cursor': ?cursor},
              ),
            );
            await store.applyRows(syncScope, objects(page['rows']));
            if (page['hasMore'] != true) break;
            final next = page['nextCursor'] as String?;
            if (next == null || next == cursor) {
              throw const ApiFailure(
                'The server returned an invalid snapshot cursor.',
              );
            }
            cursor = next;
          } while (true);
        }
        await store.setSetting(cursorKey, '$after');
        await store.setSetting('bootstrapped:$syncScope', 'true');
      }
      int? through;
      do {
        syncProgress = 'Receiving changes';
        notifyListeners();
        final page = object(
          await api.request(
            'api/sync/changes',
            sync: true,
            query: {
              'afterSequence': after,
              'take': 200,
              'throughSequence': ?through,
            },
          ),
        );
        through = number(page, 'throughSequence');
        final next = number(page, 'nextSequence');
        if (page['hasMore'] == true && next <= after) {
          throw const ApiFailure(
            'The server returned an invalid changes cursor.',
          );
        }
        await store.applyRows(
          syncScope,
          objects(page['changes']),
          cursorKey: cursorKey,
          cursor: '$next',
        );
        after = next;
        if (page['hasMore'] != true) break;
      } while (true);
      // A successful pull carries current subscription dates, including renewals.
      if (pushPaused && subscription?.isReadOnly == false) {
        pushPaused = false;
        await push();
      }
      await store.replayDeferred(syncScope);
      for (final endpoint in [
        'api/stats/leaderboard',
        'api/stats/rankings',
        'api/stats/teams',
        'api/stats/partnerships',
        'api/hall-of-fame',
      ]) {
        syncProgress = 'Downloading reports';
        notifyListeners();
        final report = await api.request(endpoint, sync: true);
        await store.setSetting(
          'report:$syncScope:$endpoint',
          jsonEncode(report),
        );
      }
      await store.log(
        syncScope,
        'Sync completed. $uploaded changes uploaded.${pushPaused ? ' Subscription expired; pending changes remain on this device.' : ''}',
      );
      syncProgress = pushPaused
          ? 'Downloaded; uploads wait for renewal'
          : 'Synced';
      markDataChanged();
    } catch (error) {
      await store.log(syncScope, 'Sync stopped: $error');
      syncProgress = 'Sync stopped. Pending changes preserved.';
      rethrow;
    } finally {
      syncing = false;
      if (_accountGone) await logout(revoke: false);
      notifyListeners();
    }
  }
}
