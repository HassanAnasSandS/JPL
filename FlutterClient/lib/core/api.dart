import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:http/http.dart' as http;

import 'models.dart';
import 'subscription.dart';

class ApiClient {
  ApiClient({
    http.Client? client,
    String? baseUrl,
    this.requestTimeout = const Duration(seconds: 25),
  }) : _client = client ?? http.Client(),
       base = Uri.parse(
         baseUrl ??
             const String.fromEnvironment(
               'API_BASE_URL',
               defaultValue: 'https://cric360.shoptick.shop/',
             ),
       );
  final http.Client _client;
  final Uri base;
  final Duration requestTimeout;
  Session? session;
  String? leagueId;
  void Function(String)? onAccountGone;
  Future<void> Function(String userId, String leagueId, SubscriptionInfo info)?
  onSubscription;
  void Function()? onDataChanged;

  Future<dynamic> request(
    String path, {
    String method = 'GET',
    Json? query,
    Object? body,
    bool sync = false,
  }) async {
    final sentSession = session, sentLeague = leagueId;
    final anonymous = path == 'api/auth/login' || path == 'api/health';
    if (session?.isAdmin == true && !anonymous && !sync) {
      throw const ApiFailure(
        'League Admin works offline. Open Sync logs to synchronize.',
      );
    }
    final uri = base
        .resolve(path)
        .replace(
          queryParameters: query?.map(
            (key, value) => MapEntry(key, value.toString()),
          ),
        );
    final request = http.Request(method, uri);
    request.headers['Accept'] = 'application/json';
    request.headers['User-Agent'] =
        'Cric360-Flutter/${Platform.operatingSystem}';
    if (!anonymous && session != null) {
      request.headers['Authorization'] = 'Bearer ${session!.token}';
      if (leagueId != null) request.headers['X-League-Id'] = leagueId!;
    }
    if (body != null) {
      request.headers['Content-Type'] = 'application/json';
      request.body = jsonEncode(body);
    }
    try {
      final response = await _client
          .send(request)
          .then(http.Response.fromStream)
          .timeout(requestTimeout);
      final subscription = SubscriptionInfo.fromHeader(
        response.headers['x-cric360-subscription'],
      );
      if (!anonymous &&
          subscription != null &&
          sentSession != null &&
          sentLeague != null) {
        await onSubscription?.call(
          sentSession.userId,
          sentLeague,
          subscription,
        );
      }
      dynamic data;
      if (response.body.isNotEmpty) {
        try {
          data = jsonDecode(response.body);
        } on FormatException {
          data = response.body;
        }
      }
      if (response.statusCode >= 200 && response.statusCode < 300) {
        if (!['GET', 'HEAD'].contains(method) &&
            !path.startsWith('api/auth/') &&
            !sync) {
          onDataChanged?.call();
        }
        return data;
      }
      final message = data is Map
          ? (data['message'] ??
                    data['title'] ??
                    'Request failed (${response.statusCode}).')
                .toString()
          : (data?.toString() ?? 'Request failed (${response.statusCode}).');
      if (!anonymous &&
          session?.token == sentSession?.token &&
          response.statusCode == 401 &&
          ((data is Map && data['code'] == 'session_expired') ||
              RegExp(
                'deleted|deactivated|no longer active',
                caseSensitive: false,
              ).hasMatch(message))) {
        onAccountGone?.call(message);
      }
      throw ApiFailure(
        message.length > 500
            ? 'Server could not complete this request (${response.statusCode}).'
            : message,
        status: response.statusCode,
        body: data,
      );
    } on TimeoutException {
      throw const ApiFailure(
        'The server is taking too long. Please try again.',
      );
    } on SocketException {
      throw const ApiFailure(
        'No connection. Your saved data is available offline.',
      );
    } on http.ClientException {
      throw const ApiFailure(
        'Could not connect to the server. Please check your connection.',
      );
    }
  }

  /// Uses the captured ending token, never the next account's credentials.
  Future<void> revokeSession(String token) async {
    if (token.isEmpty) return;
    try {
      final request = http.Request('POST', base.resolve('api/auth/logout'))
        ..headers['Authorization'] = 'Bearer $token';
      await _client
          .send(request)
          .then(http.Response.fromStream)
          .timeout(const Duration(seconds: 8));
    } catch (_) {
      // Offline/older servers must not prevent local logout.
    }
  }

  void close() => _client.close();
}
