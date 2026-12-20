import 'package:flutter_test/flutter_test.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:material_ui/material_ui.dart';
import 'package:cric360_flutter/core/api.dart';
import 'package:cric360_flutter/core/app_state.dart';
import 'package:cric360_flutter/core/store.dart';
import 'package:cric360_flutter/ui/app.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();
  for (final size in [const Size(360, 800), const Size(1280, 800)]) {
    testWidgets(
      'login fits ${size.width.toInt()} pixel screen and validates empty form',
      (tester) async {
        tester.view.physicalSize = size;
        tester.view.devicePixelRatio = 1;
        addTearDown(tester.view.resetPhysicalSize);
        addTearDown(tester.view.resetDevicePixelRatio);
        FlutterSecureStorage.setMockInitialValues({});
        final store = (await tester.runAsync(
          () => LocalStore.open(databasePath: ':memory:'),
        ))!;
        final api = ApiClient();
        final state = AppState(store, api);
        await tester.pumpWidget(Cric360App(state: state));
        await tester.pumpAndSettle();
        expect(find.text('CRIC360'), findsOneWidget);
        expect(tester.takeException(), isNull);
        await tester.tap(find.widgetWithText(FilledButton, 'Login'));
        await tester.pump();
        expect(find.text('Enter your username and password.'), findsOneWidget);
        await tester.pumpWidget(const SizedBox());
        state.dispose();
        api.close();
        await tester.runAsync(() => store.db.close());
      },
    );
  }
}
