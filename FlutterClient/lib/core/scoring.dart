import 'models.dart';

/// Delivery arithmetic follows the MAUI source: only legal deliveries count as
/// balls faced; byes/leg byes are excluded from a bowler's conceded runs.
class InningsTotal {
  const InningsTotal(this.runs, this.wickets, this.legalBalls);
  factory InningsTotal.from(List<Json> balls) => InningsTotal(
    balls.fold(
      0,
      (sum, b) => sum + number(b, 'runsOffBat') + number(b, 'extraRuns'),
    ),
    balls.where((b) => b['isWicket'] == true).length,
    balls.where((b) => b['isLegalDelivery'] == true).length,
  );
  final int runs, wickets, legalBalls;
  String get overs => '${legalBalls ~/ 6}.${legalBalls % 6}';
  double get runRate => legalBalls == 0 ? 0 : runs * 6 / legalBalls;
}

int? chaseTarget(Json match, List<Json> innings, List<Json> balls) {
  if (innings.isEmpty) return null;
  final current = innings.last;
  if (number(current, 'inningsNumber') <
      (number(match, 'format') == 1 ? 4 : 2)) {
    return null;
  }
  int completedRuns(Object? team) => innings
      .where((i) => i['id'] != current['id'] && i['battingTeamId'] == team)
      .fold(
        0,
        (sum, i) =>
            sum +
            InningsTotal.from(
              balls.where((b) => b['inningsId'] == i['id']).toList(),
            ).runs,
      );
  return (completedRuns(current['bowlingTeamId']) -
          completedRuns(current['battingTeamId']) +
          1)
      .clamp(1, 1 << 30);
}

bool followOnAvailable(Json match, List<Json> innings, List<Json> balls) {
  if (number(match, 'format') != 1 ||
      innings.length != 2 ||
      innings.last['isCompleted'] != true) {
    return false;
  }
  int runs(Json i) =>
      InningsTotal.from(balls.where((b) => b['inningsId'] == i['id']).toList())
          .runs;
  return runs(innings.first) > runs(innings.last);
}

List<Json> battingRows(List<Json> balls, Map<String, String> names) {
  final ids = balls.map((b) => textOf(b, 'batterId')).toSet();
  return ids.map((id) {
    final faced = balls.where((b) => b['batterId'] == id).toList();
    final runs = faced.fold(0, (n, b) => n + number(b, 'runsOffBat'));
    final legal = faced.where((b) => b['isLegalDelivery'] == true).length;
    final out = balls.where(
      (b) =>
          b['isWicket'] == true &&
          (b['dismissedPlayerId'] ?? b['batterId']) == id,
    );
    return <String, dynamic>{
      'playerId': id,
      'name': names[id] ?? 'Player',
      'runs': runs,
      'balls': legal,
      'fours': faced.where((b) => b['runsOffBat'] == 4).length,
      'sixes': faced.where((b) => b['runsOffBat'] == 6).length,
      'strikeRate': legal == 0
          ? '0.00'
          : (runs * 100 / legal).toStringAsFixed(2),
      'dismissal': out.isEmpty
          ? 'not out'
          : wicketLabel(number(out.last, 'wicketType')),
    };
  }).toList();
}

List<Json> bowlingRows(List<Json> balls, Map<String, String> names) {
  final ids = balls.map((b) => textOf(b, 'bowlerId')).toSet();
  return ids.map((id) {
    final bowled = balls.where((b) => b['bowlerId'] == id).toList();
    final legal = bowled.where((b) => b['isLegalDelivery'] == true).length;
    final runs = bowled.fold(
      0,
      (n, b) =>
          n +
          number(b, 'runsOffBat') +
          ([3, 4].contains(number(b, 'extraType'))
              ? 0
              : number(b, 'extraRuns')),
    );
    return <String, dynamic>{
      'playerId': id,
      'name': names[id] ?? 'Player',
      'overs': '${legal ~/ 6}.${legal % 6}',
      'runsConceded': runs,
      'wickets': bowled
          .where(
            (b) =>
                b['isWicket'] == true &&
                ![0, 4, 7].contains(number(b, 'wicketType')),
          )
          .length,
      'economy': legal == 0 ? '0.00' : (runs * 6 / legal).toStringAsFixed(2),
    };
  }).toList();
}

String wicketLabel(int type) => switch (type) {
  1 => 'bowled',
  2 => 'caught',
  3 => 'lbw',
  4 => 'run out',
  5 => 'stumped',
  6 => 'hit wicket',
  7 => 'retired',
  _ => 'out',
};

/// Determines the next end from the same strike-changing runs used in MAUI.
({String striker, String nonStriker}) nextStrike(Json ball, int legalBalls) {
  var striker = textOf(ball, 'batterId'),
      nonStriker = textOf(ball, 'nonStrikerId');
  final single =
      nonStriker == striker ||
      nonStriker.isEmpty ||
      nonStriker == '00000000-0000-0000-0000-000000000000';
  final extraType = number(ball, 'extraType');
  final runs = extraType == 1
      ? (number(ball, 'extraRuns') - 1).clamp(0, 1000)
      : number(ball, 'runsOffBat') +
            ([3, 4].contains(extraType) ? number(ball, 'extraRuns') : 0);
  if (!single && runs.isOdd) {
    final temp = striker;
    striker = nonStriker;
    nonStriker = temp;
  }
  if (!single && ball['isLegalDelivery'] == true && legalBalls % 6 == 0) {
    final temp = striker;
    striker = nonStriker;
    nonStriker = temp;
  }
  if (ball['isWicket'] == true) {
    final dismissed = textOf(
      ball,
      'dismissedPlayerId',
      textOf(ball, 'batterId'),
    );
    if (striker == dismissed) striker = '';
    if (nonStriker == dismissed) nonStriker = '';
  }
  return (striker: striker, nonStriker: nonStriker);
}
