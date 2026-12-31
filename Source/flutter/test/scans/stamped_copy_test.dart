import 'package:dtc_digitizingcontract/models/scans/signed_scan_dto.dart';
import 'package:flutter_test/flutter_test.dart';

Map<String, dynamic> _contract({
  required bool online,
  required String status,
  String? evidence,
}) => {
  'documentId': '13',
  'documentCode': 'DTC-1',
  'documentName': 'Hợp đồng',
  'customerName': 'Khách',
  'contractStatus': status,
  'totalAmount': 1,
  'signedOnline': online,
  'paperEvidenceStatus': evidence,
};

void main() {
  test('a person contract signed by OTP waits for its stamped copy', () {
    final item = SignedContractItem.fromJson(
      _contract(online: true, status: 'Signed'),
    );
    expect(item.stampedCopy, isTrue);
    expect(item.stepLabel, 'Chờ bản đóng dấu');
    expect(item.needsPaperScan, isFalse);
  });

  test('a filed stamped copy shows its review state', () {
    final item = SignedContractItem.fromJson(
      _contract(online: true, status: 'Signed', evidence: 'PendingReview'),
    );
    expect(item.stepLabel, SignedScanLabels.evidenceStatus('PendingReview'));
  });

  test('a paper contract keeps its own label', () {
    final item = SignedContractItem.fromJson(
      _contract(online: false, status: 'PendingSignature'),
    );
    expect(item.stampedCopy, isFalse);
    expect(item.stepLabel, SignedScanLabels.contractStatus('PendingSignature'));
    expect(item.needsPaperScan, isTrue);
  });

  test('the overview reads signedOnline', () {
    final overview = SignedContractOverview.fromJson({
      'documentId': '13',
      'documentName': 'Hợp đồng',
      'contractStatus': 'Signed',
      'customerName': 'Khách',
      'totalAmount': 1,
      'canUpload': true,
      'evidences': <dynamic>[],
      'signedOnline': true,
    });
    expect(overview.stampedCopy, isTrue);
  });
}
