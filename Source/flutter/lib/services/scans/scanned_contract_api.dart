import 'package:http/http.dart' as http;
import '../../models/scans/signed_scan_dto.dart';
import 'internal_api_client.dart';

// Contracts signed outside the software (old paper contracts, contracts written by a partner…): scanned, read by OCR and kept
// to be found again. The same as "Hợp đồng scan" in SystemAdmin (/api/internal/scanned-contracts).

int _int(Object? v) => v is num ? v.toInt() : int.tryParse('${v ?? ''}') ?? 0;
int? _intOrNull(Object? v) => v == null
    ? null
    : v is num
    ? v.toInt()
    : int.tryParse('$v');
String? _str(Object? v) => v == null || '$v'.trim().isEmpty ? null : '$v';
List<Map<String, dynamic>> _list(Object? v) =>
    (v is List ? v : const []).whereType<Map<String, dynamic>>().toList();

/// The list filters of the web page.
enum ScannedFilter {
  all('All', 'Tất cả'),
  review('Review', 'Cần kiểm tra'),
  noContract('NoContract', 'Chưa lập hồ sơ'),
  mine('Mine', 'Do tôi tải');

  final String value;
  final String label;
  const ScannedFilter(this.value, this.label);
}

class ScanLabelTag {
  final int id;
  final String name;
  final String color;
  ScanLabelTag.fromJson(Map<String, dynamic> j)
    : id = _int(j['labelId']),
      name = '${j['name'] ?? ''}',
      color = '${j['color'] ?? ''}';
}

/// One scanned file, as listed.
class ScannedJob {
  final int jobId;
  final String fileName;
  final int sizeBytes;
  final String ocrStatus;
  final String jobStatus;
  final int? contractId;
  final String? contractCode;
  final int? pageCount;
  final String? foundContractCode, foundTaxCode, foundCustomerName, sameFileAs;
  final List<ScanLabelTag> labels;
  final String uploadedBy;
  final DateTime createdAt;

  ScannedJob.fromJson(
    Map<String, dynamic> j, {
    required this.uploadedBy,
    required this.createdAt,
  }) : jobId = _int(j['jobId']),
       fileName = '${j['fileName'] ?? ''}',
       sizeBytes = _int(j['fileSizeBytes']),
       ocrStatus = '${j['ocrStatus'] ?? ''}',
       jobStatus = '${j['jobStatus'] ?? ''}',
       contractId = _intOrNull(j['contractId']),
       contractCode = _str(j['contractCode']),
       pageCount = _intOrNull(j['pageCount']),
       foundContractCode = _str(j['foundContractCode']),
       foundTaxCode = _str(j['foundTaxCode']),
       foundCustomerName = _str(j['foundCustomerName']),
       sameFileAs = _str(j['sameFileAs']),
       labels = _list(j['labels']).map(ScanLabelTag.fromJson).toList();

  bool get reading => jobStatus == 'QUEUED' || jobStatus == 'PROCESSING';
}

/// How many scans the employee may see, by state.
class ScannedSummary {
  final int files, review, noContract, reading, mine;
  ScannedSummary.fromJson(Map<String, dynamic> j)
    : files = _int(j['files']),
      review = _int(j['review']),
      noContract = _int(j['noContract']),
      reading = _int(j['reading']),
      mine = _int(j['mine']);

  int count(ScannedFilter f) => switch (f) {
    ScannedFilter.all => files,
    ScannedFilter.review => review,
    ScannedFilter.noContract => noContract,
    ScannedFilter.mine => mine,
  };
}

class ScannedPage {
  final List<ScannedJob> jobs;
  final int total, page, pageSize;
  final ScannedSummary summary;
  ScannedPage({
    required this.jobs,
    required this.total,
    required this.page,
    required this.pageSize,
    required this.summary,
  });
  bool get hasMore => page * pageSize < total;
}

class ScanKeyword {
  final int id;
  final String type, value, source;
  final int? page;
  ScanKeyword.fromJson(Map<String, dynamic> j)
    : id = _int(j['keywordId']),
      type = '${j['type'] ?? ''}',
      value = '${j['value'] ?? ''}',
      source = '${j['source'] ?? ''}',
      page = _intOrNull(j['page']);
}

/// One scan with what OCR read from it and the contract made from it, if any.
class ScannedJobDetail {
  final int jobId;
  final String fileName, contentType, uploadedBy, jobStatus;
  final int sizeBytes;
  final DateTime uploadedAt;
  final String keywordStatus;
  final int? pagesRead, pageCount;
  final String? keywordError;
  final List<ScanKeyword> keywords;
  final Map<String, String?> suggestion;
  final Map<String, dynamic>? contract;

  ScannedJobDetail.fromJson(Map<String, dynamic> j)
    : jobId = _int(j['jobId']),
      fileName = '${j['fileName'] ?? ''}',
      contentType = '${j['contentType'] ?? 'application/octet-stream'}',
      uploadedBy = '${j['uploadedBy'] ?? ''}',
      jobStatus = '${j['jobStatus'] ?? ''}',
      sizeBytes = _int(j['fileSizeBytes']),
      uploadedAt = DateTime.tryParse('${j['uploadedAt']}') ?? DateTime.now(),
      keywordStatus = '${(j['keywords'] as Map?)?['status'] ?? ''}',
      pagesRead = _intOrNull((j['keywords'] as Map?)?['pagesRead']),
      pageCount = _intOrNull((j['keywords'] as Map?)?['pageCount']),
      keywordError = _str((j['keywords'] as Map?)?['lastErrorCode']),
      keywords = _list(
        (j['keywords'] as Map?)?['items'],
      ).map(ScanKeyword.fromJson).toList(),
      suggestion = {
        for (final k in const [
          'contractCode',
          'taxCode',
          'phoneNumber',
          'customerName',
        ])
          k: _str((j['suggestion'] as Map?)?[k]),
      },
      contract = j['contract'] is Map<String, dynamic>
          ? j['contract'] as Map<String, dynamic>
          : null;

  bool get reading =>
      jobStatus == 'QUEUED' ||
      jobStatus == 'PROCESSING' ||
      keywordStatus == 'Pending' ||
      keywordStatus == 'Processing';
}

class ScannedContractApi {
  static InternalApiClient get _client => InternalApiClient.instance;
  static const maxFiles = 20;

  static Future<ScannedPage> list({
    ScannedFilter filter = ScannedFilter.all,
    String query = '',
    int page = 1,
    int pageSize = 20,
  }) async {
    final q = Uri.encodeQueryComponent(query.trim());
    final json =
        await _client.get(
              '/scanned-contracts/batches?page=$page&pageSize=$pageSize&filter=${filter.value}${q.isEmpty ? '' : '&q=$q'}',
            )
            as Map<String, dynamic>;
    // A batch is one upload; the list shows its files one by one, newest first.
    final jobs = [
      for (final batch in _list(json['items']))
        for (final job in _list(batch['jobs']))
          ScannedJob.fromJson(
            job,
            uploadedBy: '${batch['uploadedBy'] ?? ''}',
            createdAt:
                DateTime.tryParse('${batch['createdAt']}') ?? DateTime.now(),
          ),
    ];
    return ScannedPage(
      jobs: jobs,
      total: _int(json['total']),
      page: _int(json['page']),
      pageSize: _int(json['pageSize']),
      summary: ScannedSummary.fromJson(
        (json['summary'] as Map<String, dynamic>?) ?? const {},
      ),
    );
  }

  /// Uploads up to [maxFiles] scans at once; the server reads them with OCR afterwards.
  static Future<void> upload(List<ScanFile> files) =>
      _client.postFiles('/scanned-contracts/batches', files);

  static Future<ScannedJobDetail> job(int jobId) async =>
      ScannedJobDetail.fromJson(
        await _client.get('/scanned-contracts/jobs/$jobId')
            as Map<String, dynamic>,
      );

  /// The scan itself; [fileKey] is the employee's own key when the file is encrypted.
  static Future<http.Response> file(
    int jobId, {
    String? fileKey,
    bool download = false,
  }) => _client.download(
    '/scanned-contracts/jobs/$jobId/file${download ? '?download=true' : ''}',
    fileKey: fileKey,
  );

  static Future<void> addKeyword(int jobId, String type, String value) =>
      _client.postJson('/scanned-contracts/jobs/$jobId/keywords', {
        'type': type,
        'value': value,
      });

  static Future<void> removeKeyword(int jobId, int keywordId) =>
      _client.delete('/scanned-contracts/jobs/$jobId/keywords/$keywordId');

  static Future<void> delete(int jobId) =>
      _client.delete('/scanned-contracts/jobs/$jobId');
}

/// Vietnamese words for the states and keyword types, as on the web.
class ScannedLabels {
  static const keywordTypes = {
    'ContractCode': 'Số hợp đồng',
    'TaxCode': 'Mã số thuế',
    'PhoneNumber': 'Số điện thoại',
    'CustomerName': 'Tên khách hàng',
    'Email': 'Email',
  };

  static String job(String status) => switch (status) {
    'QUEUED' => 'Chờ đọc',
    'PROCESSING' => 'Đang đọc',
    'SUCCESS' => 'Đọc xong',
    'NEED_REVIEW' => 'Cần kiểm tra',
    'FAILED' => 'Lỗi đọc',
    _ => status,
  };

  static String error(String code) => switch (code) {
    'OcrEngineUnavailable' => 'Máy chủ OCR không phản hồi',
    'OcrEngineFailed' => 'Máy chủ OCR không đọc được bản quét',
    'OcrTimeout' => 'Đọc quá thời gian cho phép',
    'OcrUnsupportedFile' => 'Tệp không phải PDF, JPG hoặc PNG',
    'OcrPdfUnreadable' => 'Không mở được tệp PDF (tệp hỏng hoặc đặt mật khẩu)',
    'ScanFileMissing' => 'Không tìm thấy tệp của bản quét',
    'ScanFileLocked' => 'Tệp đã mã hóa, cần key để đọc lại',
    _ => code,
  };
}
