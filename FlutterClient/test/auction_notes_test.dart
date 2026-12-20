import 'package:flutter_test/flutter_test.dart';
import 'package:cric360_flutter/core/auction_notes.dart';
import 'package:cric360_flutter/core/models.dart';

void main() {
  for (final version in [2, 3]) {
    test(
      'JPL$version completion preserves metadata and fixed history slot',
      () {
        final count = version == 2 ? 15 : 12;
        final fields = List.generate(count, (i) => 'field$i')
          ..[0] = 'JPL$version'
          ..[2] = 'OWNER';
        final original = fields.join('|');
        final notes = AuctionNotes(original);
        expect(notes.ownedBy('owner'), true);
        final result = notes.complete().split('|');
        expect(result[count], '');
        expect(result[count + 1], 'DONE');
        for (var i = 0; i < count; i++) {
          expect(result[i], version == 2 && i == 12 ? '-1:0:0:' : fields[i]);
        }
        expect(AuctionNotes(result.join('|')).manuallyCompleted, true);
        expect(AuctionNotes(result.join('|')).complete(), result.join('|'));
        final history = AuctionNotes('$original|1,4,2').complete().split('|');
        expect(history[count], '1,4,2');
      },
    );
  }
  test('unsupported and future formats cannot be silently overwritten', () {
    expect(
      () => AuctionNotes('JPL1|legacy').complete(),
      throwsA(isA<ApiFailure>()),
    );
    final fields = List.filled(17, 'x')..[0] = 'JPL2';
    expect(
      () => AuctionNotes(fields.join('|')).complete(),
      throwsA(isA<ApiFailure>()),
    );
  });
}
