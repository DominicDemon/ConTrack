/*
  036 - Loại văn bản "Biên bản nghiệm thu" (mã số BBNT, ví dụ DTC-BBNT-20261207-01), một văn bản phụ thuộc của hợp đồng đã ký
  như phụ lục, biên bản bàn giao, đề nghị thanh toán. Không thêm bảng hay cột. Chạy lại nhiều lần không sao.
  sqlcmd -S localhost -d ContractManagement_Master -E -C -I -b -f 65001 -i 036-acceptance-record-type.sql
*/
SET XACT_ABORT ON;
BEGIN TRANSACTION;

IF NOT EXISTS (SELECT 1 FROM dbo.DOCUMENT_CATEGORY WHERE document_category_name = N'Biên bản nghiệm thu' OR number_code = N'BBNT')
    INSERT dbo.DOCUMENT_CATEGORY (document_category_name, is_active, effective_label, effective_required, expire_shown, expire_label, expire_required,
        items_label, items_required, item_prices, amount_required, milestones, milestones_required, parent_milestone, created_date, number_code)
    VALUES (N'Biên bản nghiệm thu', 1, N'Ngày nghiệm thu', 1, 0, N'', 0, N'Hạng mục nghiệm thu', 0, 0, 0, 0, 0, 0, SYSUTCDATETIME(), N'BBNT');

COMMIT;
SELECT document_category_id, document_category_name, number_code FROM dbo.DOCUMENT_CATEGORY WHERE number_code = N'BBNT';
