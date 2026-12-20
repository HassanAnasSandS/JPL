import 'dart:math' as math;

import 'models.dart';

// Port of Services/StrengthScores.cs. Relative scaling uses the whole league.
double _unit(num n, double start, double full) =>
    ((n - start) / (full - start)).clamp(0.0, 1.0);
double _lower(double n, double best, double worst) =>
    n.isFinite ? _unit(worst - n, 0, worst - best) : 0;
double _clamp(double n) => n.clamp(0.0, 100.0);
int _roundEven(double n) {
  final lower = n.floor();
  return n - lower == 0.5 ? (lower.isEven ? lower : lower + 1) : n.round();
}

double _n(Json p, String key) => (p[key] as num?)?.toDouble() ?? 0;
List<Json> strengthScores(List<Json> board) {
  final raw = board.map((p) {
    double n(String k) => _n(p, k);
    final runs = n('runs'),
        balls = n('ballsFaced'),
        wickets = n('wickets'),
        bowled = n('oversBowledBalls');
    final avg = n('dismissals') == 0 ? runs : runs / n('dismissals'),
        sr = balls == 0 ? 0 : runs * 100 / balls;
    final batting = runs <= 0 && balls <= 0
        ? 0.0
        : _clamp(
            (_unit(avg, 8, 42) * 34 +
                    _unit(sr, 70, 155) * 24 +
                    _unit(runs, 8, 90) * 24 +
                    _unit(n('highestScore'), 8, 55) * 8 +
                    _unit(n('fours') + n('sixes') * 1.5, 2, 25) * 5 +
                    math.min(100, n('fifties') * 18 + n('hundreds') * 35) *
                        0.05) *
                (0.82 +
                    0.18 *
                        math.min(
                          1,
                          math.max(
                            math.max(n('inningsBatted'), 1) / 4,
                            balls / 40,
                          ),
                        )),
          );
    final bowling = wickets <= 0 && bowled <= 0
        ? 0.0
        : _clamp(
            (_lower(
                          bowled == 0
                              ? double.infinity
                              : n('runsConceded') * 6 / bowled,
                          5,
                          11,
                        ) *
                        28 +
                    _lower(
                          wickets == 0
                              ? double.infinity
                              : n('runsConceded') / wickets,
                          12,
                          36,
                        ) *
                        22 +
                    _lower(
                          wickets == 0 ? double.infinity : bowled / wickets,
                          10,
                          28,
                        ) *
                        12 +
                    _unit(wickets, 1, 8) * 32 +
                    _unit(n('maidens'), 0, 4) * 6) *
                (0.80 + 0.20 * math.min(1, math.max(bowled / 36, wickets / 4))),
          );
    final actions = n('catches') + n('runOutsEffected') + n('stumpings'),
        matches = math.max(n('matches'), 1);
    final fielding = actions <= 0 && n('droppedCatches') <= 0
        ? 0.0
        : _clamp(
            (_unit(actions / matches, 0.15, 1.1) * 55 +
                    _unit(actions, 1, 8) * 30 +
                    _unit(n('stumpings'), 0, 4) * 15 -
                    _unit(n('droppedCatches'), 0, 5) * 25) *
                (0.80 + 0.20 * math.min(1, matches / 5)),
          );
    final captaincy = n('captainMatches') <= 0
        ? 0.0
        : _clamp(
            ((n('captainWon') + n('captainTied') * 0.5) /
                        n('captainMatches') *
                        62 +
                    _unit(n('captainWon'), 0, 6) * 25 +
                    _unit(n('captainMatches'), 1, 8) * 13) *
                (0.78 + 0.22 * math.min(1, n('captainMatches') / 4)),
          );
    final experience = _clamp(
      _unit(n('matches'), 0, 10) * 42 +
          _unit(n('inningsBatted'), 0, 12) * 22 +
          _unit(bowled / 6, 0, 16) * 14 +
          _unit(n('tournaments') + n('series'), 0, 5) * 12 +
          _unit(n('sessions'), 0, 8) * 10,
    );
    return <String, double>{
      'batting': batting,
      'bowling': bowling,
      'fielding': fielding,
      'allRounder': batting > 0 && bowling > 0
          ? math.sqrt(batting * bowling)
          : 0,
      'captaincy': captaincy,
      'experience': experience,
    };
  }).toList();
  if (raw.isEmpty) return [];
  final maxima = {
    for (final key in raw.first.keys)
      key: raw.map((r) => r[key]!).reduce(math.max),
  };
  return List.generate(board.length, (i) {
    final ratings = <String, int>{};
    for (final entry in raw[i].entries) {
      final n = entry.value, max = maxima[entry.key]!;
      ratings[entry.key] = n <= 0
          ? 0
          : _roundEven(
              _clamp(
                max <= 0.01
                    ? n
                    : math.min(
                        n * 0.28 + 100 * n / max * 0.72,
                        math.max(n + 18, n * 1.22),
                      ),
              ),
            );
    }
    return {...board[i], 'strength': ratings};
  });
}
