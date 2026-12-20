import 'models.dart';

DateTime? calendarDate(Object? value) {
  if (value is! String || !RegExp(r'^\d{4}-\d{2}-\d{2}$').hasMatch(value)) {
    return null;
  }
  final parsed = DateTime.tryParse(value);
  if (parsed == null || dateText(parsed) != value) return null;
  return DateTime.utc(parsed.year, parsed.month, parsed.day);
}

String dateText(DateTime date) =>
    '${date.year.toString().padLeft(4, '0')}-${date.month.toString().padLeft(2, '0')}-${date.day.toString().padLeft(2, '0')}';

class SubscriptionInfo {
  const SubscriptionInfo(this.expires, this.grace, this.trial);
  final DateTime expires, grace, trial;
  static SubscriptionInfo? fromJson(Json data) {
    final e = calendarDate(data['expiresOn']),
        g = calendarDate(data['graceEndsOn']),
        t = calendarDate(data['trialEndsOn']);
    return e == null || g == null || t == null
        ? null
        : SubscriptionInfo(e, g, t);
  }

  static SubscriptionInfo? fromHeader(String? header) {
    final fields = <String, String>{};
    for (final part in (header ?? '').split(';')) {
      final index = part.indexOf('=');
      if (index > 0) {
        fields[part.substring(0, index).trim()] = part
            .substring(index + 1)
            .trim();
      }
    }
    return fromJson({
      'expiresOn': fields['expires'],
      'graceEndsOn': fields['grace'],
      'trialEndsOn': fields['trial'],
    });
  }

  Json toJson() => {
    'expiresOn': dateText(expires),
    'graceEndsOn': dateText(grace),
    'trialEndsOn': dateText(trial),
  };
  SubscriptionStatus evaluate([DateTime? clock]) {
    final now = clock ?? DateTime.now();
    final today = DateTime.utc(now.year, now.month, now.day);
    final phase = !today.isAfter(expires)
        ? (!today.isAfter(trial) && !expires.isAfter(trial)
              ? 'Trial'
              : 'Active')
        : !today.isAfter(grace)
        ? 'Grace'
        : 'Expired';
    final days = phase == 'Expired'
        ? 0
        : (phase == 'Grace' ? grace : expires).difference(today).inDays;
    return SubscriptionStatus(this, phase, days);
  }
}

class SubscriptionStatus {
  const SubscriptionStatus(this.info, this.phase, this.daysLeft);
  final SubscriptionInfo info;
  final String phase;
  final int daysLeft;
  bool get isReadOnly => phase == 'Expired';
  bool get showWarning =>
      ['Grace', 'Expired'].contains(phase) || daysLeft <= 15;
  String get message => switch (phase) {
    'Expired' =>
      'Subscription expired on ${dateText(info.expires)}. This league is read-only until the annual fee is paid.',
    'Grace' =>
      'Subscription ended on ${dateText(info.expires)}. Pay by ${dateText(info.grace)} to keep editing this league.',
    'Trial' =>
      'Free trial ends ${dateText(info.expires)}${showWarning ? ' ($daysLeft days left). Pay the annual fee to continue' : ''}.',
    _ =>
      'Subscription active until ${dateText(info.expires)}${showWarning ? ' ($daysLeft days left). Please renew' : ''}.',
  };
}

bool isSubscriptionFailure(Object error) =>
    error is ApiFailure &&
    error.status == 403 &&
    error.body is Map &&
    (error.body as Map)['code'] == 'subscription_expired';
