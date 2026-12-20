typedef Json = Map<String, dynamic>;

Json object(Object? value) => Map<String, dynamic>.from(value as Map);
List<Json> objects(Object? value) =>
    (value as List? ?? []).map(object).toList();
String textOf(Json row, String key, [String fallback = '']) =>
    row[key]?.toString() ?? fallback;
int number(Json row, String key, [int fallback = 0]) =>
    (row[key] as num?)?.toInt() ?? fallback;

class Session {
  const Session(this.data);
  final Json data;
  String get userId => textOf(data, 'userId');
  String get username => textOf(data, 'username');
  String get token => textOf(data, 'token');
  String get role => textOf(data, 'role');
  String? get homeLeague => data['leagueId'] as String?;
  bool get isAdmin => role == 'Admin';
  bool get isGuest => role == 'Guest' || username.toLowerCase() == 'user';
  bool get isPlatform =>
      role == 'SuperAdmin' && username.toLowerCase() == 'hassananas';
  bool isHome(String? league) => homeLeague != null && homeLeague == league;
  bool canWrite(String? league) => isAdmin && isHome(league);
  bool canViewCatalog(String? league) =>
      !isGuest && (role == 'Admin' || role == 'User') && isHome(league);
  String get roleLabel => switch (role) {
    'Admin' => 'League Admin',
    'User' => 'League User',
    'SuperAdmin' => 'Super Admin',
    _ => 'Guest',
  };
}

class PageResult {
  const PageResult(this.items, this.total);
  final List<Json> items;
  final int total;
  factory PageResult.fromJson(Object? data) {
    if (data is List) return PageResult(objects(data), data.length);
    final row = object(data);
    final items = objects(row['items']);
    return PageResult(
      items,
      number(row, 'totalCount', number(row, 'total', items.length)),
    );
  }
}

class ApiFailure implements Exception {
  const ApiFailure(this.message, {this.status, this.body});
  final String message;
  final int? status;
  final Object? body;
  @override
  String toString() => message;
}
