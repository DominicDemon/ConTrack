import 'dart:convert';
import 'dart:typed_data';
import 'package:cross_file/cross_file.dart';
import 'package:dtc_digitizingcontract/models/scans/signed_scan_dto.dart';
import 'package:dtc_digitizingcontract/pages/scans/customer_contract_scan_capture_page.dart';
import 'package:dtc_digitizingcontract/pages/home_page.dart';
import 'package:dtc_digitizingcontract/pages/login_page.dart';
import 'package:dtc_digitizingcontract/pages/scans/signed_contract_detail_page.dart';
import 'package:dtc_digitizingcontract/pages/scans/signed_contract_list_page.dart';
import 'package:dtc_digitizingcontract/services/scans/customer_scan_api.dart';
import 'package:dtc_digitizingcontract/utils/scan_pdf_builder.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:flutter_dotenv/flutter_dotenv.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:image/image.dart' as img;
import 'package:shared_preferences/shared_preferences.dart';

final class _PickedFile extends PlatformFile {
  @override
  final String name;
  final Uint8List content;

  _PickedFile(this.name, this.content);

  @override
  Future<Uint8List> readAsBytes() async => content;

  @override
  Stream<Uint8List> readAsByteStream() => Stream.value(content);

  @override
  Future<int?> length() async => content.length;

  @override
  int? lengthSync() => content.length;

  @override
  Uri get uri => Uri.file(name);

  @override
  XFile get xFile => XFile.fromData(content, name: name);
}

class _FakePicker extends FilePickerPlatform {
  List<PlatformFile> next = [];

  @override
  Future<List<PlatformFile>> pickFiles({
    String? dialogTitle,
    String? initialDirectory,
    FileType type = FileType.any,
    List<String>? allowedExtensions,
    Function(FilePickerStatus)? onFileLoading,
    int compressionQuality = 0,
    AndroidOptions androidOptions = const AndroidOptions(),
    DarwinOptions darwinOptions = const DarwinOptions(),
    WindowsOptions windowsOptions = const WindowsOptions(),
    LinuxOptions linuxOptions = const LinuxOptions(),
    WebOptions webOptions = const WebOptions(),
  }) async => next;
}

Map<String, Object?> contract(String id, String code) => {
  'documentId': id,
  'documentCode': code,
  'documentName': 'Hợp đồng $code',
  'customerName': 'Công ty A',
  'contractStatus': 'Signed',
  'totalAmount': 1500000,
  'signedOnline': false,
};

Map<String, Object?> scan(String id, String fileName, {bool ready = true}) => {
  'fileId': id,
  'kind': 'Contract',
  'fileName': fileName,
  'uploadedAt': '2026-05-21T02:00:00Z',
  'matchedBy': 'Contract',
  'ready': ready,
  'status': 'Ready',
  'contractCode': 'HD-1',
  'contractName': 'Hợp đồng HD-1',
};

/// Answers /api/customer from a map the test can change.
class _Server {
  final List<http.Request> requests = [];
  final Map<String, http.Response Function(http.Request)> routes = {};

  static const _json = {'content-type': 'application/json; charset=utf-8'};
  http.Response ok(Object body) =>
      http.Response.bytes(utf8.encode(jsonEncode(body)), 200, headers: _json);
  http.Response fail(int status, String message) => http.Response.bytes(
    utf8.encode(jsonEncode({'message': message})),
    status,
    headers: _json,
  );

  _Server() {
    routes['GET /auth/csrf'] = (_) => ok({'token': 'csrf-1'});
    routes['GET /auth/me'] = (_) => ok({'mustChangePassword': false});
    routes['GET /scans'] = (_) => ok(<Object>[]);
    routes['GET /scans/contracts'] = (_) => ok(<Object>[]);
    routes['GET /file-key'] = (_) => ok({'hasKey': false});
  }

  http.Client client() => MockClient((request) async {
    requests.add(request);
    final path = request.url.path.replaceFirst('/api/customer', '');
    final handler = routes['${request.method} $path'];
    if (handler == null) {
      throw StateError('No route for ${request.method} $path');
    }
    return handler(request);
  });
}

final _contract = SignedContractItem(
  documentId: '1001',
  documentCode: 'HD-1',
  documentName: 'Hợp đồng thương mại',
  customerName: 'Công ty A',
  contractStatus: 'Signed',
  totalAmount: 1500000,
  signedOnline: false,
);

Widget app(Widget home) => MaterialApp(
  home: home,
  routes: {
    '/home': (_) => const HomePage(),
    '/scans/vault': (_) => const Scaffold(body: Text('Kho')),
  },
);

/// Every screen is laid out at the width of a small phone.
void usePhone(WidgetTester tester, {double height = 800}) {
  tester.view.physicalSize = Size(360, height);
  tester.view.devicePixelRatio = 1;
  addTearDown(tester.view.reset);
}

/// The save button spins while the confirmation is open, so the screen never settles: step past the dialog animation.
Future<void> saving(WidgetTester tester) async {
  for (var i = 0; i < 6; i++) {
    await tester.pump(const Duration(milliseconds: 100));
  }
}

/// Lets the toast timers finish and disposes the page.
Future<void> finish(WidgetTester tester) async {
  await tester.pumpWidget(const SizedBox());
  await tester.pump(const Duration(seconds: 5));
}

void main() {
  late _Server server;
  late _FakePicker picker;

  setUp(() {
    SharedPreferences.setMockInitialValues({});
    dotenv.loadFromString(envString: 'API_INTERNAL_BASE_URL=http://api.test');
    server = _Server();
    CustomerScanApi.instance.useClient(server.client());
    RememberedFileKey.forget();
    picker = _FakePicker();
    FilePickerPlatform.instance = picker;
  });

  testWidgets('login shows the server message, then opens the contract list', (
    tester,
  ) async {
    usePhone(tester);
    var signedIn = false;
    server.routes['GET /auth/me'] = (_) => signedIn
        ? server.ok({'mustChangePassword': false})
        : server.fail(401, 'Vui lòng đăng nhập.');
    server.routes['GET /scans/contracts'] = (_) =>
        server.ok([contract('1', 'HD-CUA-TOI')]);
    var wrong = true;
    server.routes['POST /auth/login'] = (_) {
      if (wrong) {
        return server.fail(401, 'Số điện thoại hoặc mật khẩu không đúng.');
      }
      signedIn = true;
      return server.ok({'mustChangePassword': false});
    };

    await tester.pumpWidget(app(const LoginPage()));
    await tester.pumpAndSettle();

    await tester.tap(find.widgetWithText(FilledButton, 'Đăng nhập'));
    await tester.pumpAndSettle();
    expect(find.text('Nhập tài khoản và mật khẩu.'), findsOneWidget);

    await tester.enterText(find.byType(TextField).at(0), '0901234567');
    await tester.enterText(find.byType(TextField).at(1), 'sai');
    await tester.tap(find.widgetWithText(FilledButton, 'Đăng nhập'));
    await tester.pumpAndSettle();
    expect(
      find.text('Số điện thoại hoặc mật khẩu không đúng.'),
      findsOneWidget,
    );

    wrong = false;
    await tester.tap(find.widgetWithText(FilledButton, 'Đăng nhập'));
    await tester.pumpAndSettle();

    final login = server.requests.lastWhere(
      (r) => r.url.path.endsWith('/auth/login'),
    );
    expect(login.headers['X-CSRF-TOKEN'], 'csrf-1');
    expect(jsonDecode(login.body), {'phone': '0901234567', 'password': 'sai'});
    expect(find.text('HD-CUA-TOI'), findsOneWidget);
    await finish(tester);
  });

  testWidgets('a temporary password must be changed on the web first', (
    tester,
  ) async {
    usePhone(tester);
    server.routes['GET /auth/me'] = (_) =>
        server.fail(401, 'Vui lòng đăng nhập.');
    server.routes['POST /auth/login'] = (_) =>
        server.ok({'mustChangePassword': true});
    server.routes['POST /auth/logout'] = (_) => http.Response('', 204);

    await tester.pumpWidget(app(const LoginPage()));
    await tester.pumpAndSettle();
    await tester.enterText(find.byType(TextField).at(0), '0901234567');
    await tester.enterText(find.byType(TextField).at(1), 'tam');
    await tester.tap(find.widgetWithText(FilledButton, 'Đăng nhập'));
    await tester.pumpAndSettle();

    expect(find.textContaining('đổi mật khẩu tạm'), findsOneWidget);
    expect(
      server.requests.where((r) => r.url.path.endsWith('/auth/logout')),
      hasLength(1),
    );
    expect(find.byType(SignedContractListPage), findsNothing);
    await finish(tester);
  });

  testWidgets(
    'the list shows contracts and scans and filters both by the search',
    (tester) async {
      usePhone(tester, height: 1400);
      server.routes['GET /scans/contracts'] = (_) =>
          server.ok([contract('1', 'HD-MUA'), contract('2', 'HD-BAN')]);
      server.routes['GET /scans'] = (_) => server.ok([
        scan('7', 'ban-scan-mua.pdf'),
        scan('8', 'cho-cap-quyen.pdf', ready: false),
      ]);

      await tester.pumpWidget(app(const SignedContractListPage()));
      await tester.pumpAndSettle();

      expect(find.text('HD-MUA'), findsOneWidget);
      expect(find.text('HD-BAN'), findsOneWidget);
      expect(find.text('Bạn chưa có key xem bản scan.'), findsOneWidget);

      await tester.enterText(find.byType(TextField).last, 'hd-ban');
      await tester.pumpAndSettle();
      expect(find.text('HD-MUA'), findsNothing);
      expect(find.text('HD-BAN'), findsOneWidget);

      await tester.tap(find.text('Bản scan'));
      await tester.pumpAndSettle();
      expect(find.text('Không tìm thấy bản scan phù hợp'), findsOneWidget);

      await tester.enterText(find.byType(TextField).last, '');
      await tester.pumpAndSettle();
      expect(find.text('ban-scan-mua.pdf'), findsOneWidget);
      expect(find.text('Chờ cấp quyền'), findsOneWidget);
      // Without a key no scan can be opened.
      final view = tester.widget<TextButton>(
        find.widgetWithText(TextButton, 'Xem'),
      );
      expect(view.onPressed, isNull);
      await finish(tester);
    },
  );

  testWidgets('a scan opens with the key, which is then remembered', (
    tester,
  ) async {
    usePhone(tester, height: 1400);
    server.routes['GET /file-key'] = (_) => server.ok({'hasKey': true});
    server.routes['GET /scans'] = (_) => server.ok([scan('7', 'anh-scan.png')]);
    final png = Uint8List.fromList(
      img.encodePng(img.Image(width: 4, height: 4)),
    );
    server.routes['GET /scans/7/file'] = (_) =>
        http.Response.bytes(png, 200, headers: {'content-type': 'image/png'});

    await tester.pumpWidget(app(const SignedContractListPage()));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Bản scan'));
    await tester.pumpAndSettle();

    await tester.tap(find.widgetWithText(TextButton, 'Xem'));
    await tester.pumpAndSettle();
    expect(find.text('Nhập key xem bản scan của bạn.'), findsOneWidget);

    await tester.enterText(find.byType(TextField).first, 'khoa-cua-toi');
    await tester.tap(find.widgetWithText(TextButton, 'Xem'));
    await tester.pumpAndSettle();

    final opened = server.requests.lastWhere(
      (r) => r.url.path.endsWith('/scans/7/file'),
    );
    expect(opened.headers['X-File-Key'], 'khoa-cua-toi');
    expect(find.byType(InteractiveViewer), findsOneWidget);
    expect(RememberedFileKey.value, 'khoa-cua-toi');
    await tester.pageBack();
    await tester.pumpAndSettle();
    await finish(tester);
  });

  testWidgets('a picked PDF is saved to the contract after confirming', (
    tester,
  ) async {
    usePhone(tester);
    server.routes['POST /scans/contracts/1001/scans'] = (_) =>
        server.ok({'fileId': '9'});

    await tester.pumpWidget(app(SignedContractDetailPage(contract: _contract)));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Tạo bản scan'));
    await tester.pumpAndSettle();

    await tester.tap(find.text('Lưu bản scan'));
    await tester.pumpAndSettle();
    expect(find.text('Hãy chụp hoặc chọn bản scan.'), findsOneWidget);

    picker.next = [
      _PickedFile(
        'may-scan.pdf',
        Uint8List.fromList(utf8.encode('%PDF-1.4 scan')),
      ),
    ];
    await tester.tap(find.text('Chọn PDF / ảnh'));
    await tester.pumpAndSettle();
    expect(find.text('may-scan.pdf'), findsOneWidget);

    await tester.tap(find.text('Lưu bản scan'));
    await saving(tester);
    expect(find.text('Lưu bản scan?'), findsOneWidget);
    await tester.tap(find.widgetWithText(FilledButton, 'Lưu'));
    await tester.pumpAndSettle();

    final upload = server.requests.lastWhere(
      (r) => r.method == 'POST' && r.url.path.endsWith('/scans'),
    );
    expect(upload.headers['X-CSRF-TOKEN'], 'csrf-1');
    expect(
      latin1.decode(upload.bodyBytes),
      contains('filename="may-scan.pdf"'),
    );
    // Saved: the capture and the detail page both close.
    expect(find.byType(CustomerContractScanCapturePage), findsNothing);
    expect(find.byType(SignedContractDetailPage), findsNothing);
    await finish(tester);
  });

  testWidgets('an expired session asks to sign in again and keeps the scan', (
    tester,
  ) async {
    usePhone(tester);
    server.routes['GET /auth/me'] = (_) =>
        server.fail(401, 'Vui lòng đăng nhập.');
    server.routes['POST /scans/contracts/1001/scans'] = (_) =>
        server.fail(401, 'Vui lòng đăng nhập.');
    server.routes['POST /auth/login'] = (_) =>
        server.ok({'mustChangePassword': false});

    await tester.pumpWidget(
      app(CustomerContractScanCapturePage(contract: _contract)),
    );
    await tester.pumpAndSettle();
    picker.next = [
      _PickedFile(
        'may-scan.pdf',
        Uint8List.fromList(utf8.encode('%PDF-1.4 scan')),
      ),
    ];
    await tester.tap(find.text('Chọn PDF / ảnh'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Lưu bản scan'));
    await saving(tester);
    await tester.tap(find.widgetWithText(FilledButton, 'Lưu'));
    await saving(tester);
    expect(find.byType(LoginPage), findsOneWidget);

    await tester.enterText(find.byType(TextField).at(0), '0901234567');
    await tester.enterText(find.byType(TextField).at(1), 'dung');
    await tester.tap(find.widgetWithText(FilledButton, 'Đăng nhập'));
    await tester.pumpAndSettle();

    expect(find.byType(LoginPage), findsNothing);
    expect(find.text('may-scan.pdf'), findsOneWidget);
    await finish(tester);
  });

  test('pages are joined into one PDF', () async {
    final page = Uint8List.fromList(
      img.encodePng(img.Image(width: 400, height: 600)),
    );
    final pdf = await ScanPdfBuilder.build([page, page]);
    expect(latin1.decode(pdf.sublist(0, 5)), '%PDF-');
  });
}
