import 'models.dart';

/// Only modifies the documented completion/round slots. Unrelated packed fields
/// (claims, history, groups, blind rounds and jokers) are retained verbatim.
class AuctionNotes {
  AuctionNotes(String notes) : fields = notes.split('|');
  final List<String> fields;
  bool get supported =>
      fields.first == 'JPL2' && fields.length >= 15 ||
      fields.first == 'JPL3' && fields.length >= 12;
  int get markerIndex => fields.first == 'JPL3' ? 13 : 16;
  String? get creatorId => supported ? fields[2] : null;
  bool get manuallyCompleted =>
      supported && fields.length > markerIndex && fields[markerIndex] == 'DONE';
  bool ownedBy(String userId) =>
      creatorId?.toLowerCase() == userId.toLowerCase();
  String complete() {
    if (!supported) {
      throw const ApiFailure(
        'This older auction format must be completed in MAUI.',
      );
    }
    if (manuallyCompleted) return fields.join('|');
    // Unknown future fields cannot safely be interpreted by this version.
    if (fields.length > markerIndex && fields[markerIndex].isNotEmpty) {
      throw const ApiFailure(
        'This auction uses a newer format. Update the app before changing it.',
      );
    }
    final next = [...fields];
    if (next.first == 'JPL2') {
      next[12] = '-1:0:0:'; // Drop open round; no sale awarded.
    }
    while (next.length <= markerIndex) {
      next.add('');
    }
    next[markerIndex] = 'DONE';
    final packed = next.join('|');
    if (packed.length > 500) {
      throw const ApiFailure(
        'Auction setup exceeds the supported storage limit.',
      );
    }
    return packed;
  }
}
