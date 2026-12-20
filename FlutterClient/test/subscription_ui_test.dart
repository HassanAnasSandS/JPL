import 'dart:convert';
import 'dart:io';
import 'dart:ui' as ui;

import 'package:flutter/rendering.dart';
import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:cric360_flutter/core/api.dart';
import 'package:cric360_flutter/core/app_state.dart';
import 'package:cric360_flutter/core/models.dart';
import 'package:cric360_flutter/core/store.dart';
import 'package:cric360_flutter/ui/app.dart';
import 'package:cric360_flutter/ui/subscription_page.dart';

void main() {
  for (final size in [const Size(360, 800), const Size(1280, 800)]) {
    testWidgets(
      'subscription fee workflow fits ${size.width.toInt()}px and uses current API contract',
      (tester) async {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        final store = (await tester.runAsync(
          () => LocalStore.open(databasePath: ':memory:'),
        ))!;
        final requests = <http.Request>[];
        final data = <String, dynamic>{
          'leagueId': 'league',
          'leagueName': 'Weekend League',
          'status': {
            'phase': 'Active',
            'message': 'Subscription active until 2027-12-03.',
            'trialEndsOn': '2026-06-03',
            'paidThrough': '2027-12-03',
            'graceEndsOn': '2027-12-10',
          },
          'payments': [
            {
              'id': 'payment',
              'amount': 12000,
              'currency': 'PKR',
              'paidOn': '2026-12-03',
              'method': 'Bank transfer',
              'years': 1,
              'periodStart': '2026-12-04',
              'periodEnd': '2027-12-03',
              'reference': 'BANK-123',
              'isVoided': false,
            },
          ],
        };
        final api =
            ApiClient(
                client: MockClient((r) async {
                  requests.add(r);
                  return http.Response(jsonEncode(data), 200);
                }),
              )
              ..session = const Session({
                'userId': 'platform',
                'username': 'HassanAnas',
                'role': 'SuperAdmin',
                'token': 'opaque',
              });
        final state = AppState(store, api), key = GlobalKey();
        await tester.runAsync(() async {
          final font = FontLoader('OpenSans')
            ..addFont(rootBundle.load('assets/fonts/OpenSans-Regular.ttf'));
          await font.load();
          final icons = FontLoader('MaterialIcons')
            ..addFont(rootBundle.load('fonts/MaterialIcons-Regular.otf'));
          await icons.load();
        });
        await tester.pumpWidget(
          RepaintBoundary(
            key: key,
            child: MaterialApp(
              debugShowCheckedModeBanner: false,
              theme: cricTheme(),
              home: SubscriptionPage(
                state: state,
                league: const {'id': 'league', 'name': 'Weekend League'},
              ),
            ),
          ),
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        expect(find.text('Payment history'), findsOneWidget);
        final boundary =
            key.currentContext!.findRenderObject()! as RenderRepaintBoundary;
        await tester.runAsync(() async {
          final picture = await boundary.toImage(pixelRatio: 1);
          final bytes = await picture.toByteData(
            format: ui.ImageByteFormat.png,
          );
          picture.dispose();
          final output = File(
            'build/review/subscription-${size.width.toInt()}.png',
          );
          await output.parent.create(recursive: true);
          await output.writeAsBytes(bytes!.buffer.asUint8List());
        });
        await tester.tap(find.text('Record payment'));
        await tester.pumpAndSettle();
        await tester.tap(
          find.widgetWithText(FilledButton, 'Record payment').last,
        );
        await tester.pumpAndSettle();
        expect(
          find.text('Enter an amount from 0.01 to 100,000,000.'),
          findsOneWidget,
        );
        await tester.enterText(find.byType(TextFormField).first, '5000');
        await tester.tap(
          find.widgetWithText(FilledButton, 'Record payment').last,
        );
        await tester.pumpAndSettle();
        expect(tester.takeException(), isNull);
        final post = requests.singleWhere((r) => r.method == 'POST');
        expect(post.url.path, '/api/leagues/league/subscription/payments');
        final body = object(jsonDecode(post.body));
        expect(body['amount'], 5000);
        expect(body['years'], 1);
        expect(body['method'], 'Cash');
        expect(body['paidOn'], matches(RegExp(r'^\d{4}-\d{2}-\d{2}$')));
        await tester.pumpWidget(const SizedBox());
        state.dispose();
        api.close();
        await tester.runAsync(() => store.db.close());
      },
    );
  }
}
