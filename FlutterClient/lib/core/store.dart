import 'dart:convert';
import 'dart:io';

import 'package:path/path.dart' as p;
import 'package:path_provider/path_provider.dart';
import 'package:sqflite/sqflite.dart';
import 'package:sqflite_common_ffi/sqflite_ffi.dart' as ffi;
import 'package:uuid/uuid.dart';

import 'models.dart';

const uuid = Uuid();
const compositeKeys = <String, List<String>>{
  'TeamPlayer': ['teamId', 'playerId'],
  'AuctionCaptain': ['auctionId', 'playerId'],
  'VenueBookingParticipant': ['venueBookingId', 'playerId'],
  'ExpenseContribution': ['expenseId', 'playerId'],
  'TournamentTeam': ['tournamentId', 'teamId'],
};
String recordKey(String type, Json data) {
  if (!compositeKeys.containsKey(type)) return textOf(data, 'id');
  final keys = [...compositeKeys[type]!]..sort();
  if (keys.any((k) => textOf(data, k).isEmpty)) {
    throw StateError('Missing relationship identifier for $type.');
  }
  return jsonEncode({for (final k in keys) k: data[k]});
}

String syncEntityId(String type, Json data) => compositeKeys.containsKey(type)
    ? textOf(data, compositeKeys[type]!.first)
    : textOf(data, 'id');

/// Own database; never opens the MAUI database. Every row is account/league scoped.
class LocalStore {
  LocalStore(this.db);
  static bool _desktopConfigured = false;
  final Database db;
  static Future<LocalStore> open({String? databasePath}) async {
    if ((Platform.isWindows || Platform.isLinux) && !_desktopConfigured) {
      ffi.sqfliteFfiInit();
      databaseFactory = ffi.databaseFactoryFfi;
      _desktopConfigured = true;
    }
    final path =
        databasePath ??
        p.join(
          (await getApplicationSupportDirectory()).path,
          'cric360_flutter_v1.db',
        );
    final db = await openDatabase(
      path,
      version: 3,
      onConfigure: (db) async {
        await db.rawQuery('PRAGMA journal_mode=WAL');
        await db.execute('PRAGMA synchronous=NORMAL');
        await db.execute('PRAGMA busy_timeout=8000');
      },
      onCreate: (db, _) async {
        await db.execute(
          'CREATE TABLE entities(scope TEXT NOT NULL,type TEXT NOT NULL,id TEXT NOT NULL,payload TEXT NOT NULL, name TEXT NOT NULL DEFAULT \'\', deleted INTEGER NOT NULL DEFAULT 0,PRIMARY KEY(scope,type,id))',
        );
        await db.execute(
          'CREATE INDEX entity_list ON entities(scope,type,deleted,name)',
        );
        await db.execute(
          'CREATE TABLE outbox(sequence INTEGER PRIMARY KEY AUTOINCREMENT,scope TEXT NOT NULL,key TEXT UNIQUE NOT NULL,type TEXT NOT NULL,id TEXT NOT NULL,operation TEXT NOT NULL,payload TEXT NOT NULL,base TEXT,error TEXT)',
        );
        await db.execute(
          'CREATE INDEX pending_scope ON outbox(scope,sequence)',
        );
        await db.execute(
          'CREATE TABLE settings(key TEXT PRIMARY KEY,value TEXT NOT NULL)',
        );
        await db.execute(
          'CREATE TABLE logs(id INTEGER PRIMARY KEY AUTOINCREMENT,scope TEXT NOT NULL,time TEXT NOT NULL,message TEXT NOT NULL)',
        );
        await _createReferences(db);
        await _createDeferred(db);
      },
      onUpgrade: (db, oldVersion, newVersion) async {
        if (oldVersion < 2) {
          await _createReferences(db);
          final rows = await db.query('entities');
          for (final row in rows) {
            await _indexReferences(
              db,
              row['scope'] as String,
              row['type'] as String,
              row['id'] as String,
              object(jsonDecode(row['payload'] as String)),
            );
          }
        }
        if (oldVersion < 3) await _createDeferred(db);
      },
    );
    return LocalStore(db);
  }

  static Future<void> _createDeferred(DatabaseExecutor db) async {
    await db.execute(
      'CREATE TABLE deferred(scope TEXT NOT NULL,type TEXT NOT NULL,id TEXT NOT NULL,row_json TEXT NOT NULL,PRIMARY KEY(scope,type,id))',
    );
  }

  /// Acknowledgement and removal of superseded remote data are atomic. A failed
  /// push never comes here, so its idempotency key and conflict base survive.
  Future<void> acknowledge(String scope, Json queued) async {
    await db.transaction((tx) async {
      await tx.delete(
        'outbox',
        where: 'scope=? AND key=?',
        whereArgs: [scope, queued['key']],
      );
      await tx.delete(
        'deferred',
        where: 'scope=? AND type=? AND id=?',
        whereArgs: [scope, queued['type'], queued['id']],
      );
    });
  }

  Future<int> deferredCount(String scope) async =>
      (await db.rawQuery('SELECT COUNT(*) AS n FROM deferred WHERE scope=?', [
            scope,
          ])).first['n']
          as int;

  Future<void> replayDeferred(String scope) async {
    final rows = await db.query(
      'deferred',
      where: 'scope=?',
      whereArgs: [scope],
    );
    await applyRows(
      scope,
      rows.map((r) => object(jsonDecode(r['row_json'] as String))).toList(),
    );
  }

  static Future<void> _createReferences(DatabaseExecutor db) async {
    await db.execute(
      'CREATE TABLE entity_refs(scope TEXT NOT NULL,type TEXT NOT NULL,id TEXT NOT NULL,field TEXT NOT NULL,target TEXT NOT NULL,PRIMARY KEY(scope,type,id,field,target))',
    );
    await db.execute(
      'CREATE INDEX reference_target ON entity_refs(scope,target,field,type)',
    );
  }

  static Future<void> _indexReferences(
    DatabaseExecutor db,
    String scope,
    String type,
    String id,
    Json data,
  ) async {
    await db.delete(
      'entity_refs',
      where: 'scope=? AND type=? AND id=?',
      whereArgs: [scope, type, id],
    );
    for (final entry in data.entries) {
      if (entry.key == 'id' || entry.key == 'leagueId') continue;
      final values = entry.key.endsWith('Id') && entry.value is String
          ? [entry.value]
          : entry.key.endsWith('Ids') && entry.value is List
          ? entry.value as List
          : const [];
      for (final value in values) {
        if (value is String && value.isNotEmpty) {
          await db.insert('entity_refs', {
            'scope': scope,
            'type': type,
            'id': id,
            'field': entry.key,
            'target': value,
          }, conflictAlgorithm: ConflictAlgorithm.ignore);
        }
      }
    }
  }

  Future<String?> setting(String key) async {
    final rows = await db.query('settings', where: 'key=?', whereArgs: [key]);
    return rows.isEmpty ? null : rows.first['value'] as String;
  }

  Future<void> setSetting(String key, String value) async => db.insert(
    'settings',
    {'key': key, 'value': value},
    conflictAlgorithm: ConflictAlgorithm.replace,
  );
  Future<PageResult> page(
    String scope,
    String type, {
    int skip = 0,
    int take = 30,
    String q = '',
  }) async {
    final args = [
      scope,
      type,
      '%${q.replaceAll('\\', '\\\\').replaceAll('%', '\\%').replaceAll('_', '\\_')}%',
    ];
    const where =
        "scope=? AND type=? AND deleted=0 AND name LIKE ? ESCAPE '\\'";
    final rows = await db.query(
      'entities',
      where: where,
      whereArgs: args,
      orderBy: 'name COLLATE NOCASE,id',
      offset: skip,
      limit: take,
    );
    final count =
        Sqflite.firstIntValue(
          await db.rawQuery('SELECT COUNT(*) FROM entities WHERE $where', args),
        ) ??
        0;
    return PageResult(
      rows.map((r) => object(jsonDecode(r['payload'] as String))).toList(),
      count,
    );
  }

  Future<List<Json>> all(String scope, String type) async =>
      (await page(scope, type, take: 1000000)).items;
  Future<List<Json>> related(
    String scope,
    String type,
    String foreignKey,
    String id,
  ) async {
    if (!const [
      'matchId',
      'inningsId',
      'sessionId',
      'teamId',
      'tournamentId',
      'seriesId',
      'expenseId',
      'venueBookingId',
      'auctionId',
    ].contains(foreignKey)) {
      throw ArgumentError('Unsupported relationship');
    }
    final rows = await db.rawQuery(
      'SELECT e.payload FROM entities e JOIN entity_refs r ON r.scope=e.scope AND r.type=e.type AND r.id=e.id WHERE e.scope=? AND e.type=? AND e.deleted=0 AND r.field=? AND r.target=?',
      [scope, type, foreignKey, id],
    );
    return rows.map((r) => object(jsonDecode(r['payload'] as String))).toList();
  }

  Future<List<String>> references(String scope, String id) async {
    final rows = await db.rawQuery(
      'SELECT DISTINCT e.type FROM entities e JOIN entity_refs r ON r.scope=e.scope AND r.type=e.type AND r.id=e.id WHERE e.scope=? AND e.deleted=0 AND e.id<>? AND r.target=?',
      [scope, id, id],
    );
    return rows.map((r) => r['type'] as String).toList();
  }

  Future<Json?> get(String scope, String type, String id) async {
    final rows = await db.query(
      'entities',
      where: 'scope=? AND type=? AND id=?',
      whereArgs: [scope, type, id],
    );
    return rows.isEmpty
        ? null
        : object(jsonDecode(rows.first['payload'] as String));
  }

  Future<void> put(
    DatabaseExecutor tx,
    String scope,
    String type,
    String id,
    Json data, {
    bool deleted = false,
  }) async {
    await tx.insert('entities', {
      'scope': scope,
      'type': type,
      'id': id,
      'payload': jsonEncode(data),
      'name':
          data['fullName'] ??
          data['name'] ??
          data['title'] ??
          data['username'] ??
          id,
      'deleted': deleted || data['isDeleted'] == true ? 1 : 0,
    }, conflictAlgorithm: ConflictAlgorithm.replace);
    await _indexReferences(tx, scope, type, id, data);
  }

  Future<void> save(
    String scope,
    String type,
    Json data, {
    bool delete = false,
  }) async {
    await saveBatch(scope, [(type: type, data: data, delete: delete)]);
  }

  Future<void> saveBatch(
    String scope,
    List<({String type, Json data, bool delete})> changes,
  ) async {
    await db.transaction((tx) async {
      for (final change in changes) {
        await _save(tx, scope, change.type, change.data, change.delete);
      }
    });
  }

  Future<void> _save(
    DatabaseExecutor tx,
    String scope,
    String type,
    Json data,
    bool delete,
  ) async {
    final id = recordKey(type, data);
    if (id.isEmpty) throw StateError('A record identifier is required.');
    final rows = await tx.query(
      'entities',
      where: 'scope=? AND type=? AND id=?',
      whereArgs: [scope, type, id],
    );
    final base = rows.isEmpty ? null : rows.first['payload'];
    final pending = {...data, if (delete) 'isDeleted': true};
    await put(tx, scope, type, id, pending, deleted: delete);
    await tx.insert('outbox', {
      'scope': scope,
      'key': uuid.v4(),
      'type': type,
      'id': id,
      'operation': delete ? 'delete' : 'upsert',
      'payload': jsonEncode(pending),
      'base': base,
    });
  }

  Future<List<Json>> pending(String scope) async => (await db.query(
    'outbox',
    where: 'scope=?',
    whereArgs: [scope],
    orderBy: 'sequence',
  )).map(object).toList();
  Future<void> applyRows(
    String scope,
    List<Json> rows, {
    String? cursorKey,
    String? cursor,
  }) async {
    await db.transaction((tx) async {
      for (final row in rows) {
        final type = textOf(row, 'entityType');
        final key = textOf(row, 'entityKey');
        final decodedKey = key.startsWith('{')
            ? object(jsonDecode(key))
            : <String, dynamic>{'id': key};
        final id = compositeKeys.containsKey(type)
            ? recordKey(type, decodedKey)
            : textOf(decodedKey, 'id', key);
        final pending = await tx.query(
          'outbox',
          columns: ['sequence'],
          where: 'scope=? AND type=? AND id=?',
          whereArgs: [scope, type, id],
          limit: 1,
        );
        if (pending.isNotEmpty) {
          await tx.insert('deferred', {
            'scope': scope,
            'type': type,
            'id': id,
            'row_json': jsonEncode(row),
          }, conflictAlgorithm: ConflictAlgorithm.replace);
          continue;
        }
        final payload = object(jsonDecode(textOf(row, 'payloadJson', '{}')));
        await put(
          tx,
          scope,
          type,
          id,
          payload,
          deleted: textOf(row, 'operation').toLowerCase() == 'delete',
        );
        await tx.delete(
          'deferred',
          where: 'scope=? AND type=? AND id=?',
          whereArgs: [scope, type, id],
        );
      }
      if (cursorKey != null) {
        await tx.insert('settings', {
          'key': cursorKey,
          'value': cursor!,
        }, conflictAlgorithm: ConflictAlgorithm.replace);
      }
    });
  }

  Future<void> log(String scope, String message) async => db.insert('logs', {
    'scope': scope,
    'time': DateTime.now().toIso8601String(),
    'message': message,
  });
  Future<List<Json>> logs(String scope) async => (await db.query(
    'logs',
    where: 'scope=?',
    whereArgs: [scope],
    orderBy: 'id DESC',
    limit: 100,
  )).map(object).toList();
}
