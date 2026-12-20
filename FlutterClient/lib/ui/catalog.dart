import 'package:material_ui/material_ui.dart';

import '../core/models.dart';

class Module {
  const Module(
    this.title,
    this.endpoint,
    this.type,
    this.icon, {
    this.catalog = false,
    this.fields = const [],
    this.detailSuffix = '',
    this.tabs = const {},
  });
  final String title, endpoint, type, detailSuffix;
  final IconData icon;
  final bool catalog;
  final List<FieldSpec> fields;
  final Map<String, String> tabs;
  bool get editable => fields.isNotEmpty;
}

class FieldSpec {
  const FieldSpec(
    this.key,
    this.label, {
    this.kind = 'text',
    this.required = false,
    this.initial,
    this.options = const {},
    this.lookup,
    this.children = const [],
  });
  final String key, label, kind;
  final bool required;
  final dynamic initial;
  final Map<String, String> options;
  final String? lookup;
  final List<FieldSpec> children;
}

const active = FieldSpec('isActive', 'Active', kind: 'bool', initial: true);
const name = FieldSpec('name', 'Name', required: true);
const paymentFields = [
  FieldSpec(
    'playerId',
    'Player',
    kind: 'lookup',
    lookup: 'Player',
    required: true,
  ),
  FieldSpec('amount', 'Amount', kind: 'decimal', initial: 0, required: true),
  FieldSpec(
    'status',
    'Payment status',
    kind: 'enum',
    initial: 'Pending',
    options: {'Pending': 'Pending', 'Paid': 'Paid'},
  ),
];
const formatFields = [
  FieldSpec(
    'format',
    'Innings',
    kind: 'enumInt',
    initial: 0,
    options: {'0': 'Single innings', '1': 'Double innings'},
  ),
  FieldSpec(
    'oversMode',
    'Overs mode',
    kind: 'enumInt',
    initial: 0,
    options: {'0': 'Per innings', '1': 'Shared match pool', '2': 'Unlimited'},
  ),
  FieldSpec(
    'oversLimit',
    'Overs limit',
    kind: 'int',
    initial: 8,
    required: true,
  ),
];
const matchFields = [
  FieldSpec(
    'teamAId',
    'Team A',
    kind: 'lookup',
    lookup: 'Team',
    required: true,
  ),
  FieldSpec(
    'teamBId',
    'Team B',
    kind: 'lookup',
    lookup: 'Team',
    required: true,
  ),
  FieldSpec('formatId', 'Format preset', kind: 'lookup', lookup: 'Format'),
  ...formatFields,
  FieldSpec(
    'lastBatsmanCanBatAsSingleWicket',
    'Last batsman can bat alone',
    kind: 'bool',
    initial: false,
  ),
  FieldSpec(
    'bowlerMaxOvers',
    'Maximum overs per bowler (0 = unlimited)',
    kind: 'int',
    initial: 0,
  ),
];
const modules = <Module>[
  Module(
    'Players',
    'api/players',
    'Player',
    Icons.people_outline,
    catalog: true,
    fields: [
      FieldSpec('fullName', 'Full name', required: true),
      FieldSpec('nickName', 'Nickname'),
      FieldSpec('playingRole', 'Playing role'),
      FieldSpec('battingStyle', 'Batting style'),
      FieldSpec('bowlingStyle', 'Bowling style'),
      FieldSpec('bio', 'Bio', kind: 'multiline'),
      active,
    ],
  ),
  Module(
    'Teams',
    'api/teams',
    'Team',
    Icons.groups_outlined,
    catalog: true,
    fields: [
      name,
      FieldSpec('playerIds', 'Squad', kind: 'multi', lookup: 'Player'),
      FieldSpec(
        'playingPlayerIds',
        'Playing XI',
        kind: 'multi',
        lookup: 'Player',
      ),
      FieldSpec('captainPlayerId', 'Captain', kind: 'lookup', lookup: 'Player'),
      active,
    ],
  ),
  Module(
    'Matches',
    'api/matches',
    'Match',
    Icons.sports_cricket_outlined,
    detailSuffix: '/scorecard',
    fields: [
      FieldSpec('title', 'Title', required: true),
      ...matchFields,
      FieldSpec('matchDateUtc', 'Match date', kind: 'date', required: true),
      FieldSpec('venue', 'Venue'),
      FieldSpec(
        'tossWinnerTeamId',
        'Toss winner',
        kind: 'lookup',
        lookup: 'Team',
      ),
      FieldSpec(
        'tossWinnerBatsFirst',
        'Toss winner bats first',
        kind: 'bool',
        initial: true,
      ),
      FieldSpec('liveStreamUrl', 'Live stream URL'),
    ],
  ),
  Module(
    'Nets Practice',
    'api/netsessions',
    'NetSession',
    Icons.sports_baseball_outlined,
    detailSuffix: '/scorecard',
    fields: [
      name,
      FieldSpec('sessionDateUtc', 'Session date', kind: 'date', required: true),
      FieldSpec('playerIds', 'Participants', kind: 'multi', lookup: 'Player'),
    ],
  ),
  Module(
    'Tournaments',
    'api/tournaments',
    'Tournament',
    Icons.emoji_events_outlined,
    fields: [
      name,
      FieldSpec(
        'venueId',
        'Venue',
        kind: 'lookup',
        lookup: 'Venue',
        required: true,
      ),
      FieldSpec('formatId', 'Format preset', kind: 'lookup', lookup: 'Format'),
      ...formatFields,
      FieldSpec(
        'groupCount',
        'Groups',
        kind: 'enumInt',
        initial: 1,
        options: {'1': '1 group', '2': '2 groups', '4': '4 groups'},
      ),
      FieldSpec(
        'roundRobinType',
        'Round robin',
        kind: 'enumInt',
        initial: 0,
        options: {'0': 'Single round robin', '1': 'Double round robin'},
      ),
      FieldSpec(
        'knockoutFormat',
        'Knockout',
        kind: 'enumInt',
        initial: 2,
        options: {
          '0': 'Quarter finals',
          '1': 'Playoff',
          '2': 'Semi finals',
          '3': 'Final only',
          '4': 'None',
        },
      ),
      FieldSpec(
        'teams',
        'Teams and groups',
        kind: 'rows',
        children: [
          FieldSpec(
            'teamId',
            'Team',
            kind: 'lookup',
            lookup: 'Team',
            required: true,
          ),
          FieldSpec(
            'groupNumber',
            'Group',
            kind: 'enumInt',
            initial: 1,
            options: {
              '1': 'Group 1',
              '2': 'Group 2',
              '3': 'Group 3',
              '4': 'Group 4',
            },
          ),
        ],
      ),
    ],
  ),
  Module(
    'Series',
    'api/series',
    'Series',
    Icons.view_carousel_outlined,
    fields: [
      name,
      ...matchFields,
      FieldSpec(
        'venueId',
        'Venue',
        kind: 'lookup',
        lookup: 'Venue',
        required: true,
      ),
      FieldSpec(
        'matchCount',
        'Matches',
        kind: 'enumInt',
        initial: 3,
        options: {
          '1': '1',
          '2': '2',
          '3': '3',
          '4': '4',
          '5': '5',
          '6': '6',
          '7': '7',
        },
      ),
    ],
  ),
  Module('Auction/Drafting', 'api/auctions', 'Auction', Icons.gavel_outlined),
  Module(
    'Venues',
    'api/venues',
    'Venue',
    Icons.stadium_outlined,
    catalog: true,
    fields: [name],
  ),
  Module(
    'Venue Bookings',
    'api/venuebookings',
    'VenueBooking',
    Icons.calendar_month_outlined,
    catalog: true,
    fields: [
      FieldSpec(
        'venueId',
        'Venue',
        kind: 'lookup',
        lookup: 'Venue',
        required: true,
      ),
      FieldSpec('bookingDateUtc', 'Booking date', kind: 'date', required: true),
      FieldSpec(
        'bookedByPlayerId',
        'Booked by',
        kind: 'lookup',
        lookup: 'Player',
        required: true,
      ),
      FieldSpec(
        'bookingCost',
        'Booking cost',
        kind: 'decimal',
        required: true,
        initial: 0,
      ),
      FieldSpec(
        'participants',
        'Participants',
        kind: 'rows',
        children: paymentFields,
      ),
    ],
  ),
  Module(
    'Expenses',
    'api/expenses',
    'Expense',
    Icons.receipt_long_outlined,
    catalog: true,
    fields: [
      name,
      FieldSpec(
        'purchasedByPlayerId',
        'Purchased by',
        kind: 'lookup',
        lookup: 'Player',
        required: true,
      ),
      FieldSpec(
        'amount',
        'Total amount',
        kind: 'decimal',
        required: true,
        initial: 0,
      ),
      FieldSpec(
        'contributions',
        'Contributions',
        kind: 'rows',
        children: paymentFields,
      ),
    ],
  ),
  Module(
    'Formats',
    'api/formats',
    'Format',
    Icons.tune,
    catalog: true,
    fields: [name, ...formatFields],
  ),
  Module(
    'Statistics',
    'api/stats/leaderboard',
    'Statistics',
    Icons.bar_chart,
    tabs: {
      'Batting': 'api/stats/leaderboard',
      'Teams': 'api/stats/teams',
      'Partnerships': 'api/stats/partnerships',
    },
  ),
  Module(
    'Rankings',
    'api/stats/rankings',
    'Rankings',
    Icons.leaderboard_outlined,
  ),
  Module(
    'Hall of Fame',
    'api/hall-of-fame',
    'HallOfFame',
    Icons.workspace_premium_outlined,
  ),
  Module('Strength Meter', 'api/stats/leaderboard', 'Strength', Icons.speed),
];
const platformModules = [
  Module(
    'Users',
    'api/users',
    'User',
    Icons.manage_accounts_outlined,
    fields: [
      FieldSpec('username', 'Username', required: true),
      FieldSpec('password', 'Password (leave blank to keep)', kind: 'password'),
      FieldSpec(
        'role',
        'Role',
        kind: 'enum',
        required: true,
        initial: 'User',
        options: {
          'Admin': 'League Admin',
          'User': 'League User',
          'Guest': 'Guest',
        },
      ),
      FieldSpec('leagueId', 'League', kind: 'lookup', lookup: 'League'),
      FieldSpec('whatsAppNumber', 'WhatsApp number'),
      active,
    ],
  ),
  Module(
    'Leagues',
    'api/leagues/manage',
    'League',
    Icons.public,
    fields: [name, active],
  ),
];
String titleFor(Json row) {
  for (final key in [
    'fullName',
    'name',
    'title',
    'playerName',
    'teamName',
    'username',
    'venueName',
    'label',
  ]) {
    if (textOf(row, key).isNotEmpty) return textOf(row, key);
  }
  return 'Details';
}

String humanize(String value) => value
    .replaceAllMapped(RegExp(r'([a-z])([A-Z])'), (m) => '${m[1]} ${m[2]}')
    .replaceFirstMapped(RegExp(r'^.'), (m) => m[0]!.toUpperCase())
    .replaceAll('Utc', '');
