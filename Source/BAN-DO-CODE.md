# Bản đồ code ConTrack

Dùng để trả lời nhanh: bấm nút này thì gọi hàm nào, dữ liệu kiểm tra ở đâu, lưu vào bảng nào. Bản đồ ghi tên file và tên hàm, không ghi số dòng. Trong VS Code bấm `Ctrl+P` rồi gõ tên file, hoặc `Ctrl+T` rồi gõ tên hàm.

**Mục lục**

1. [Các phần của hệ thống](#1-các-phần-của-hệ-thống)
2. [Cách tự lần từ một nút bấm](#2-cách-tự-lần-từ-một-nút-bấm)
3. [Đường đi của một hợp đồng](#3-đường-đi-của-một-hợp-đồng)
4. [Từng chức năng](#4-từng-chức-năng)
5. [App điện thoại](#5-app-điện-thoại)
6. [Muốn sửa kiểm tra dữ liệu thì sửa ở đâu](#6-muốn-sửa-kiểm-tra-dữ-liệu-thì-sửa-ở-đâu)
7. [Quyền](#7-quyền)
8. [Việc chạy nền, email, SMS, file](#8-việc-chạy-nền-email-sms-file)
9. [Các bảng trong database](#9-các-bảng-trong-database)
10. [Khi nào phải sửa bản đồ này](#10-khi-nào-phải-sửa-bản-đồ-này)
11. [Danh sách toàn bộ API](#11-danh-sách-toàn-bộ-api)

---

## 1. Các phần của hệ thống

| Phần | Thư mục | Cổng | Ai dùng |
|---|---|---|---|
| Web nhân viên | `SystemAdmin/` | 3001 | Sale, Hành chính, Kỹ thuật, Sếp, quản trị |
| Web khách hàng | `Frontend/` | 3000 | Khách hàng |
| App điện thoại | `flutter/` | | Nhân viên và khách hàng |
| Backend | `Backend/` | 5005 | Cả ba phần trên gọi vào |
| Code dùng chung | `Shared/` | | Hai web |
| OnlyOffice (Docker) | `docker-compose.onlyoffice.yml` | 8080 | Soạn Word trong trình duyệt, đổi Word sang PDF |

Backend chia 4 lớp:

| Lớp | Thư mục | Chứa gì |
|---|---|---|
| API | `ContractManagement.API/Internal/` | Nhận yêu cầu, kiểm tra đăng nhập và quyền, gọi service |
| Application | `ContractManagement.Application/Features/Internal/` | Kiểu dữ liệu vào/ra, interface, vài service và luật kiểm tra |
| Domain | `ContractManagement.Domain/Services/` | Luật nghiệp vụ thuần, không đụng database |
| Infrastructure | `ContractManagement.Infrastructure/` | Đọc ghi database, file, email, SMS, đọc chữ bản scan |

Các file API:

| File | Phụ trách |
|---|---|
| `InternalHost.cs` | Khởi động backend, đăng ký service, kiểm tra quyền dùng chung (`Screen`, `PermissionGroup`) |
| `InternalHost.Accounts.cs` | Đăng nhập, hồ sơ cá nhân, nhân viên |
| `InternalHost.Catalog.cs` | Khách hàng, sản phẩm, phòng ban, danh sách chọn, tài khoản khách |
| `InternalHost.Quotations.cs` | Báo giá |
| `InternalHost.Contracts.cs` | Nháp hợp đồng, phiên bản, duyệt, gửi khách, thông báo, sắp hết hạn |
| `InternalHost.DraftWord.cs` | Nội dung Word của nháp |
| `InternalHost.Templates.cs` | Mẫu văn bản, loại văn bản, quy tắc số |
| `InternalHost.Signing.cs` | Ký, hợp đồng đã ký, thanh toán, bàn giao |
| `InternalHost.Tickets.cs` | Yêu cầu hỗ trợ phía nhân viên |
| `ScanEndpoints.cs` | Bản ký giấy, bản scan, key mã hóa, máy scan |
| `OnlyOfficeEndpoints.cs` | Phiên mở OnlyOffice |
| `CustomerPortalEndpoints.cs` | Mọi API của khách hàng |
| `SearchablePdfEndpoint.cs` | Ghép ảnh từ app thành PDF tìm được chữ |

Tên service trong API thường là interface. Interface và class thật:

| Interface | Class thật |
|---|---|
| `IInternalRepository` | `InternalRepository` |
| `IContractReviewRepository` | `ContractReviewRepository` (phía nhân viên) |
| `ICustomerPortalRepository` | `CustomerPortalRepository` (phía khách, cùng nằm trong `ContractReviewRepository.cs`) |
| `IInternalSigningService` | `InternalSigningService` (công ty ký) |
| `ICustomerSigningService` | `CustomerSigningService` (khách ký) |
| `IEmployeeAdmin` | `EmployeeAdminRepository` |
| `ICatalogAdmin` | `CatalogRepository` |
| `ISupportTicketService` | `SupportTicketService` |

## 2. Cách tự lần từ một nút bấm

Ví dụ nút **Lưu nháp**:

1. **Tìm chữ trên nút.** `Ctrl+Shift+F`, gõ `Lưu nháp`, ra `draft-editor.tsx`.
2. **Xem `onClick`.** Nút gọi hàm `save`.
3. **Xem địa chỉ API trong hàm đó.** `save` gọi `internalApi` với `/contract-drafts`.
4. **Tra địa chỉ** ở [mục 11](#11-danh-sách-toàn-bộ-api). Ra file API `InternalHost.Contracts.cs` và hàm `InternalDraftService.Save`.
5. **Mở hàm đó** bằng phím F12. Nếu ra interface thì bấm Ctrl+F12 để tới code thật.

Lần ngược, từ một hàm backend muốn biết nút nào gọi: bấm `Shift+F12` ở hàm để ra API, rồi `Ctrl+Shift+F` địa chỉ API trong web và app.

Các hàm gọi API của từng phần:

| Phần | File | Tiền tố địa chỉ được tự thêm |
|---|---|---|
| Web nhân viên | `SystemAdmin/services/internal-api.ts` (`internalApi`) | `/api/internal` |
| Web nhân viên, phần scan và key | `SystemAdmin/services/scans/http.ts` | `/api/internal` |
| Web khách | `Frontend/services/customer-api.ts` | `/api/customer` |
| App, nhân viên | `flutter/lib/services/scans/internal_api_client.dart` | `/api/internal` |
| App, khách | `flutter/lib/services/scans/customer_scan_api.dart` | `/api/customer` |

Hai web không gọi thẳng cổng 5005. `next.config.mjs` của mỗi web chuyển tiếp sang backend.

## 3. Đường đi của một hợp đồng

Trạng thái là cột trạng thái của bảng `CONTRACT_DOCUMENTS`, tên trong code ở `ContractDocumentStatus` (`ContractReviewPolicy.cs`).

| Bước | Ai làm | Hàm backend | Trạng thái sau bước đó |
|---|---|---|---|
| 1. Lưu nháp | Sale hoặc Hành chính | `InternalDraftService.Save` | 0 `Draft` |
| 2. Trình Hành chính | Sale | `InternalApprovalService.Act` (`submit`) | 2 `PendingApproval`, phiên bản bị khóa |
| 3a. Trả lại chỉnh sửa | Hành chính | `InternalApprovalService.Act` (`return`) | 0 `Draft`, mở khóa |
| 3b. Duyệt cho gửi khách | Hành chính | `InternalApprovalService.Act` (`approve`) | Vẫn 2, được phép gửi |
| 4. Gửi khách xem | Sale hoặc Hành chính | `ContractReviewRepository.SendReview` | 1 `Negotiating` |
| 5a. Khách đồng ý | Khách | `CustomerPortalRepository.Respond` | 2 `PendingApproval` |
| 5b. Khách yêu cầu sửa | Khách | `CustomerPortalRepository.Respond` | 1 `Negotiating`, tạo phiên bản mới bằng `CreateVersion` |
| 5c. Khách từ chối | Khách | `CustomerPortalRepository.Respond` | 7 `Rejected`. Sau đó `Followup`: thương lượng tiếp (1) hoặc đóng hồ sơ (6 `Cancelled`) |
| 6. Duyệt lần cuối | Hành chính | `ContractReviewRepository.ResolveInternalApproval` | 3 `PendingSignature`, từ chối thì về 1 |
| 7a. Ký điện tử | Sếp ký trước, khách ký sau | `InternalSigningService.SignCompany`, `CustomerSigningService.PortalSign` | 4 `Signed` |
| 7b. Ký giấy | Hành chính nhận bản scan và xác nhận | `SignedEvidenceService.UploadAsync`, `SignedEvidenceService.AcceptAsync` | 4 `Signed` |

Cần nhớ:

- Hợp đồng do Hành chính tạo bỏ qua bước 2, 3 và 6 (`InternalRepository.IsOfficeOrigin`). Hồ sơ gia hạn do Sếp tạo cũng bỏ qua bước 6 (`DirectorOrigin`).
- Khách là doanh nghiệp (`PartyType` = `BUSINESS`) thì ký giấy, khách cá nhân thì ký điện tử bằng OTP.
- Trạng thái 5 `Completed` có trong code để đọc, hiện chưa có chỗ nào chuyển hợp đồng sang 5.
- Luật được sửa, được gửi, được trả lời nằm ở `ContractReviewPolicy`: `CanEdit`, `CanSend`, `CanRespond`, `CanCreateVersion`, `Followup`.

## 4. Từng chức năng

Địa chỉ API dưới đây viết gọn, bỏ `/api/internal` (nhân viên) và `/api/customer` (khách).

### 4.1 Đăng nhập, mật khẩu, hồ sơ cá nhân

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Nhân viên đăng nhập, `/internal-login` | `internal-login.tsx` | `/auth/login` | `InternalRepository.Authenticate` |
| Nhân viên đổi mật khẩu | `change-password.tsx`, `profile-page.tsx` | `/auth/change-password` | `EmployeeAdminRepository.ChangePassword` |
| Nhân viên đổi email, `/workspace/profile` | `profile-page.tsx` | `/profile/email/code`, `/profile/email` | `EmployeeProfileService.SendEmailCodeAsync`, `EmployeeProfileService.ConfirmEmailAsync` |
| Khách đăng nhập, `/portal/login` | `Frontend/app/portal/login/page.tsx` | `/auth/login` | `CustomerPortalRepository.Login` |
| Khách quên mật khẩu, `/portal/forgot-password` | `Frontend/app/portal/forgot-password/page.tsx` | `/auth/forgot-password`, `/auth/reset-password` | `CustomerProfileService.ForgotPasswordAsync`, `CustomerProfileService.ResetPasswordAsync` |
| Khách đổi mật khẩu, `/portal/change-password` | `Frontend/app/portal/change-password/page.tsx` | `/auth/change-password` | `CustomerPortalRepository.ChangePassword` |
| Khách đổi email, `/portal/profile` | `Frontend/app/portal/profile/page.tsx` | `/profile/email/code`, `/profile/email` | `CustomerProfileService.SendEmailCodeAsync`, `CustomerProfileService.ConfirmEmailAsync` |

- **Phiên đăng nhập:** cookie, tạo ở `SessionSignIn.cs`. Nhân viên và khách dùng hai cookie khác nhau, khai báo trong `InternalHost.cs`.
- **Chặn thử mật khẩu:** giới hạn số lần theo máy ở `InternalHost.cs` (`AddRateLimiter`), khóa theo tài khoản ngay trong API đăng nhập.
- **Kiểm tra:** `EmployeeAdminRules.IsValidPassword`, `CustomerPasswordRules.IsValid`.
- **Bảng:** `EMPLOYEE`, `CUSTOMER`, `AUDIT_LOG`.

### 4.2 Nhân viên và phòng ban

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Danh sách, `/workspace/admin/employees` | `admin/employees/page.tsx` | `/admin/employees` | `EmployeeAdminRepository.Employees` |
| Tạo tài khoản | `employee-dialogs.tsx` (`EmployeeFormDialog`) | `/admin/employees` | `EmployeeAdminRepository.Create` |
| Đổi phòng ban, chức vụ | `employee-dialogs.tsx` | `/admin/employees/{id}/position` | `EmployeeAdminRepository.SetPosition` |
| Khóa, mở khóa | `admin/employees/page.tsx` | `/admin/employees/{id}/status` | `EmployeeAdminRepository.SetStatus` |
| Đặt lại mật khẩu | `admin/employees/page.tsx` | `/admin/employees/{id}/reset-password` | `EmployeeAdminRepository.ResetPassword` |
| Phòng ban, `/workspace/admin/departments` | `catalog-dialogs.tsx` (`DepartmentFormDialog`) | `/org/departments/{id}` | `CatalogRepository.UpdateDepartment` |

- **Kiểm tra:** `EmployeeAdminRules` trong `InternalContracts.cs`, `CatalogRules.Department` trong `InternalCatalog.cs`.
- **Bảng:** `EMPLOYEE`, `EMPLOYEE_DEPARTMENT`, `EMPLOYEE_ROLE`, `DEPARTMENT`, `SYSTEM_ROLE`, `SYSTEM_ROLE_PERMISSION`.
- **Test:** `EmployeeAdminRulesTests.cs`, `EmployeeProfileTests.cs`.

### 4.3 Khách hàng

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Danh sách, `/workspace/customers` | `customers/page.tsx` | `/crm/customers` | `CatalogRepository.Customers` |
| Thêm khách hàng | `catalog-dialogs.tsx` (`CustomerFormDialog`) | `/crm/customers` | `InternalRepository.CreateCustomer`, email chào từ `CustomerWelcomeMailer.TrySendAsync` |
| Sửa | `catalog-dialogs.tsx` (`CustomerFormDialog`) | `/crm/customers/{id}` | `CatalogRepository.UpdateCustomer` |
| Thêm công ty của khách | `catalog-dialogs.tsx` (`addCompany`) | `/crm/customers/{id}/businesses` | `InternalRepository.CreateBusiness` |
| Khóa, mở khóa | `customers/page.tsx` | `/crm/customers/{id}/status` | `CatalogRepository.SetCustomerStatus` |
| Đổi người phụ trách | `customers/page.tsx` | `/crm/customers/{id}/owner` | `CatalogRepository.SetCustomerOwner` |
| Tạo tài khoản khách | `review-panel.tsx` (`issueCustomerPassword`), `catalog-dialogs.tsx` | `/customers/{id}/account` | `ContractReviewRepository.CreateCustomerAccount` |
| Cấp lại mật khẩu tạm | như trên | `/customers/{id}/reset-temp-password` | `ContractReviewRepository.ResetTemporaryPassword` |

- **Ô nhập khi tạo khách nhanh** (trong hợp đồng và báo giá): `customer-create-fields.tsx`.
- **Kiểm tra:** `CatalogRules.Customer` và `CatalogRules.Holder` trong `InternalCatalog.cs`, số điện thoại ở `PhoneNumber.Normalize`.
- **Bảng:** `CUSTOMER`, `CUSTOMER_BUSINESS`.
- **Test:** `CatalogRulesTests.cs`, `CustomerAccountTests.cs`, `CustomerLookupTests.cs`.

### 4.4 Sản phẩm và dịch vụ

Màn `/workspace/catalog` đang ẩn khỏi menu (`internal-nav.ts`).

- **Màn hình:** `catalog/page.tsx`, hộp thoại `ProductFormDialog` trong `catalog-dialogs.tsx`.
- **API:** `/catalog/products`, `/catalog/categories`, `/catalog/services` → `CatalogRepository.SaveProduct`, `CatalogRepository.Products`.
- **Kiểm tra:** `CatalogRules.Product`. **Bảng:** `PRODUCTS`, `CATEGORIES`, `SERVICES`, `SERVICE_TYPES`.

### 4.5 Báo giá

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Danh sách, `/workspace/quotations` | `quotations/page.tsx` | `/quotations` | `QuotationDocumentService.List` |
| Tạo báo giá, `/workspace/quotations/new` | `quotations/new/page.tsx` | `/quotations` | `QuotationDocumentService.Create` |
| Lưu phiên bản, `/workspace/quotations/{id}` | `quotations/[id]/page.tsx` (`save`) | `/quotations/{id}/file` | `QuotationDocumentService.Save` |
| Nhân bản | `duplicate` | `/quotations/{id}/duplicate` | `QuotationDocumentService.Duplicate` |
| Chọn khách nhận | `selectCustomerForSending` | `/quotations/{id}/customer` | `QuotationDocumentService.AssignCustomer` |
| Xác nhận gửi | `send` | `/quotations/{id}/send` | `ContractReviewRepository.SendReview` |
| Đặt hạn mới và gửi lại link | `openResendConfirmation`, `send` | `/contract-reviews/{id}/resend-link` | `ContractReviewRepository.ResendLink` |
| Xóa nháp | `deleteDraft` | `/quotations/{id}` | `ContractHardDelete.DeleteQuotationDraft` |

- Web gọi API qua `quotations-api.ts`. File Word/Excel mở bằng `onlyoffice-editor.tsx`.
- Báo giá nằm chung bảng `CONTRACT_DOCUMENTS` với hợp đồng, loại 99 (`QuotationDocumentService.DocumentType`).
- `/workspace/quotation-templates` chỉ chuyển sang màn mẫu văn bản.
- **Kiểm tra:** `QuotationDocumentService.ValidateDocument`, hạn link ở `QuotationReviewLinkPolicy`.
- **Test:** `QuotationDraftCreateTests.cs`, `QuotationDraftDeletionTests.cs`.

### 4.6 Mẫu văn bản, loại văn bản, quy tắc số

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Danh sách mẫu, `/workspace/templates` | `templates/page.tsx` | `/contract-template-library` | `InternalRepository.TemplateLibrary` |
| Sửa tên, loại, mẫu cha | `catalog-dialogs.tsx` (`TemplateInfoDialog`) | `/contract-templates/{id}` | `InternalRepository.UpdateTemplate` |
| Ẩn, khôi phục mẫu | `templates/page.tsx` | `/contract-templates/{id}`, `/contract-templates/{id}/restore` | `InternalRepository.DeleteTemplate`, `InternalRepository.RestoreTemplate` |
| Tạo mẫu, `/workspace/templates/new` | `template-editor.tsx`, `template-upload.tsx` (`openEditor`, `createBlank`) | `/contract-templates/word/extract`, `/contract-templates/word/blank` | `InternalWordTemplates.Extract` |
| Sửa mẫu, `/workspace/templates/{id}` | `template-upload.tsx` (`openEditor`) | `/template-library/{id}/editor` | `InternalWordTemplates.OpenTemplate` |
| Lưu mẫu | `template-upload.tsx` (`saveTemplate`) | `/contract-templates/word/activate`, `/template-library/{id}` | `InternalWordTemplates.Activate` |
| Thông số in (lề, cỡ chữ) | `contract-format-panel.tsx`, `use-contract-format.ts` | `/contract-templates/{id}/format` | `ContractFormatSettings.Save` |
| Loại văn bản, `/workspace/document-categories` | `catalog-dialogs.tsx` (`DocumentCategoryDialog`) | `/document-categories`, `/document-categories/{id}` | `DocumentCategories.Create`, `DocumentCategories.Update`, `DocumentCategories.Delete` |
| Quy tắc số, `/workspace/number-rules` | `number-rule.tsx` (`save`) | `/number-rules/{owner}` | `ContractNumberRules.Save` |
| Mã theo loại văn bản | `number-type-codes.tsx` (`save`) | `/number-rules/types/{id}` | `DocumentCategories.SetNumberCode` |

- `/workspace/templates/{id}/format` là link cũ, chỉ chuyển về danh sách mẫu.
- **Đọc và ghi file Word:** `InternalWordDocument.cs` (điền dữ liệu, bảng hạng mục, đổi PDF), `InternalWordDetails.cs` (đọc thông tin các bên từ Word).
- **Mẫu cha, mẫu con:** `TemplateHierarchy.Validate`.
- **Cấp số hợp đồng:** thủ tục SQL `AllocateFormattedContractNumber`, gọi khi lưu nháp lần đầu trong `InternalRepository.Save`.
- **Bảng:** `CONTRACT_TEMPLATE`, `CONTRACT_TEMPLATE_FIELDS`, `CONTRACT_FORMAT_SETTING`, `DOCUMENT_CATEGORY`, `CONTRACT_NUMBER_RULE`, `CONTRACT_NUMBER_COUNTER`, `FILE_STORAGE`.
- **Test:** `InternalWordDocumentTests.cs`, `InternalWordDetailsTests.cs`, `TemplateHierarchyTests.cs`, `ContractFormatTests.cs`, `ContractNumberRuleTests.cs`, `DocumentNumberCodeTests.cs`.

### 4.7 Soạn hợp đồng

Màn `/workspace/contracts/drafts/new` và `/workspace/contracts/drafts/{id}`, file chính `draft-editor.tsx`.

| Khu vực trên màn | File |
|---|---|
| Khung chính, nút Lưu nháp | `draft-editor.tsx` |
| Thông tin chung: tên, ngày hiệu lực, giá trị | `draft-general-section.tsx` |
| Hợp đồng gốc, văn bản đi kèm | `draft-attached-sections.tsx`, `use-draft-relations.ts` |
| Bên A, Bên B, chọn và tạo khách | `draft-party-sections.tsx`, `use-draft-customer.ts` |
| Điều khoản (mẫu không có Word) | `draft-terms-section.tsx` |
| Công ty của khách, lịch thanh toán | `draft-details.tsx` |
| Khung soạn Word | `template-upload.tsx`, `onlyoffice-editor.tsx`, `word-clause-form.tsx`, `word-table-editor.tsx` |
| Ô nhập dùng chung | `draft-fields.tsx`, `number-input.tsx` |
| Xem bản in | `word-draft-preview.tsx`, `word-read-view.tsx`, `draft-preview.tsx` |
| Trình duyệt nội bộ | `approval-panel.tsx` |
| Gửi khách, góp ý, phiên bản, ký | `review-panel.tsx` |

| Bấm gì | Hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Lưu nháp | `draft-editor.tsx` (`save`) | `/contract-drafts`, `/contract-drafts/{id}` | `InternalDraftService.Save`, rồi `InternalRepository.Save` |
| Mở Word để sửa | `template-upload.tsx` (`openDraftOffice`) | `/contract-drafts/{id}/word/office-open` | `InternalWordTemplates.OfficeOpen` |
| Điền dữ liệu | `template-upload.tsx` (`refillDraftOffice`) | `/contract-drafts/{id}/word/office-refill` | `InternalWordTemplates.OfficeRefill` |
| Xem trước bản in | `template-upload.tsx` (`printDraft`) | `/contract-drafts/{id}/word/office-preview` | `InternalWordTemplates.OfficePreview` |
| Lấy lại thông tin khách hàng | `use-draft-customer.ts` (`refillCustomer`) | `/customers/{id}/profile` | `InternalRepository.CustomerProfileFor` |
| Tạo và chọn khách hàng | `use-draft-customer.ts` (`createCustomer`) | `/customers` | `InternalRepository.CreateCustomer` |
| Lưu công ty | `draft-details.tsx` | `/customers/{id}/businesses` | `InternalRepository.CreateBusiness` |

Nháp chưa lưu lần nào thì phần Word dùng `/contract-drafts/from-template/{id}/word/office-open`, hồ sơ gia hạn dùng `/contract-drafts/from-renewal/{id}/word/office-open`.

**Bấm Lưu nháp thì chạy lần lượt:**

1. `save` trong `draft-editor.tsx`: kiểm tra đã chọn khách, lấy file Word đang mở, gửi lên.
2. `InternalDraftService.Save`: kiểm tra quyền, mẫu, khách, công ty, sản phẩm. Gọi `DraftValidation.RequireContractDates` và `DraftValidation.Prepare`.
3. `InternalRepository.Save`: cấp số nếu là hợp đồng mới, ghi hợp đồng, phiên bản, điều khoản, hạng mục, lịch thanh toán, file Word.
4. Có người khác vừa lưu trước thì trả lỗi 409, màn hình hiện nút **Tải lại bản mới**.

- **Kiểm tra trên web:** `draft-validation.ts`, `document-rules.ts`, `draft-money.ts`. Chi tiết ở [mục 6](#6-muốn-sửa-kiểm-tra-dữ-liệu-thì-sửa-ở-đâu).
- **Bảng:** `CONTRACT_DOCUMENTS`, `CONTRACT_VERSION`, `CONTRACT_DYNAMIC_VALUES` (toàn bộ nội dung nháp, khóa `SnapshotKey`), `CONTRACT_TERM`, `CONTRACT_DOCUMENT_ITEMS`, `CONTRACT_PAYMENT_MILESTONE`, `CONTRACT_DOCUMENT_RELATION`, `CONTRACT_DOCUMENT_FILES`, `FILE_STORAGE`.
- **Test:** `InternalDraftTests.cs`, `DraftCompletionTests.cs`, `DraftContractDateTests.cs`, `DraftSendCompletenessTests.cs`, `WordItemsTableTests.cs`.

### 4.8 Danh sách hợp đồng, xóa, gia hạn, văn bản phụ thuộc

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Danh sách, `/workspace/contracts/drafts` | `progress-list.tsx` | `/contract-progress` | `ContractProgressService.List` |
| Sắp hết hạn, `/workspace/contracts/expiring` | `progress-list.tsx` (`renderExpiry`) | `/contracts/expiring` | `ContractExpiryReminders.Expiring` |
| Xóa hợp đồng bị từ chối hoặc đã hủy | `progress-list.tsx` (`remove`) | `/contract-drafts/{id}` | `ContractHardDelete.Delete` |
| Gia hạn | `draft-editor.tsx` | `/contract-drafts/{id}/renewal-source` | `InternalDraftService.RenewalSource` |
| Tạo văn bản phụ thuộc | `dependent-document-dialog.tsx` (`create`) | `/contract-drafts/{id}/dependent-templates` | `InternalRepository.DependentSource` |
| Tổng quan, `/workspace` | `SystemAdmin/app/workspace/page.tsx` | `/contract-progress`, `/contracts/expiring`, `/company-signing/queue` | như trên |

- `/workspace/contracts` và `/workspace/contracts/archive` chỉ chuyển sang danh sách hợp đồng. Các mục con trong menu ở `contract-tabs.tsx`.
- Giá trị in từ hợp đồng gốc sang phụ lục, biên bản: `DependentDocuments`.
- **Test:** `DirectorRenewalTests.cs`, `ContractExpiryReminderTests.cs`, `ContractProgressLiveTests.cs`.

### 4.9 Duyệt nội bộ trước khi gửi khách

Tất cả ở `approval-panel.tsx`, backend `InternalApprovalService.cs`.

| Bấm gì | Hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Trình Hành chính, Duyệt cho gửi khách, Trả lại chỉnh sửa | `act` | `/contract-drafts/{id}/approval/{action}` | `InternalApprovalService.Act` |
| Gửi nhận xét | `sendComments` | `/contract-drafts/{id}/internal-comments` | `InternalApprovalService.Comment` |

- Nội dung đổi sau khi trình thì phải trình lại, so bằng `ContentHash`.
- **Bảng:** `CONTRACT_APPROVAL_REQUEST`, `APPROVAL_WORKFLOW`, `AUDIT_LOG`, `NOTIFICATION`. **Test:** `InternalApprovalTests.cs`.

### 4.10 Gửi khách, góp ý, phiên bản mới

Phía nhân viên, tất cả ở `review-panel.tsx`:

| Bấm gì | Hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Gửi khách xem | `send` | `/contract-drafts/{id}/send-review` | `ContractReviewRepository.SendReview` |
| Gửi lại link | `resendLink` | `/contract-reviews/{id}/resend-link` | `ContractReviewRepository.ResendLink` |
| Gửi lại mã OTP | trong nút | `/contract-reviews/{id}/resend-otp` | `ReviewLinkOtp.ResendByEmployee` |
| Tạo phiên bản mới để chỉnh sửa | `newVersion` | `/contract-drafts/{id}/versions` | `ContractReviewRepository.CreateVersion` |
| Thương lượng tiếp, Đóng hồ sơ | `followup` | `/contract-reviews/{id}/followup` | `ContractReviewRepository.Followup` |
| Trả lời góp ý | trong nút | `/contract-reviews/{id}/comments` | `ContractReviewRepository.EmployeeComment` |
| Đánh dấu đã xử lý | `act` | `/contract-comments/{id}/resolve` | `ContractReviewRepository.ResolveComment` |
| Duyệt và gửi Sếp ký, Duyệt chuyển ký giấy, Từ chối | `decideApproval` | `/contract-drafts/{id}/internal-approval` | `ContractReviewRepository.ResolveInternalApproval`, rồi `InternalSigningService.StartAfterFinalApproval` |

Phía khách:

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Mở link trong email, `/portal/review/{token}` | `review-link.tsx` (`requestOtp`, `verify`) | `/link/status`, `/link/otp`, `/link/verify` | `CustomerPortalRepository.OpenLink`, `ReviewLinkOtp.Issue`, `ReviewLinkOtp.Verify` |
| Danh sách, `/portal/contracts` | `Frontend/app/portal/contracts/page.tsx` | `/reviews` | `CustomerPortalRepository.Reviews` |
| Xem hợp đồng, `/portal/contracts/{reviewId}` | `review-view.tsx`, `review-document.tsx`, `review-word.tsx` | `/reviews/{id}` | `CustomerPortalRepository.Review` |
| Đồng ý, Yêu cầu sửa, Từ chối | `review-view.tsx` (`respond`) | `/reviews/{id}/respond` | `CustomerPortalRepository.Respond` |
| Thêm góp ý | `review-view.tsx` (`sendComment`) | `/reviews/{id}/comments` | `CustomerPortalRepository.Comment` |
| Sửa, xóa góp ý | `review-view.tsx` (`saveEdit`, `removeComment`) | `/reviews/{id}/comments/{commentId}` | `CustomerPortalRepository.EditComment`, `CustomerPortalRepository.DeleteComment` |

- **Trước khi gửi, kiểm tra đủ thông tin:** web `sendIssues`, backend `DraftValidation.SendIssues` và `DraftCompletionPolicy`.
- **Email gửi link:** `ReviewLinkMailer.Send`. **Link và mã:** `ReviewLink`, chỉ lưu bản băm của link.
- **Bảng:** `CONTRACT_REVIEW_REQUEST`, `CONTRACT_ACCESS_LINK`, `CONTRACT_NEGOTIATION_COMMENT`, `CONTRACT_APPROVAL_REQUEST`, `NOTIFICATION`.
- **Test:** `ContractReviewPolicyTests.cs`, `ContractReviewTests.cs`, `CustomerCommentEditTests.cs`, `FinalCheckTurnsTests.cs`.

### 4.11 Ký điện tử

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Tạo phiên ký | `review-panel.tsx` (`ensureSigning`) | `/contract-drafts/{id}/ensure-signing` | `InternalSigningService.StartAfterFinalApproval` |
| Sếp mở danh sách chờ ký, `/workspace/contracts/company-signing` | `company-signing/page.tsx` | `/company-signing/queue` | `InternalSigningService.Queue` |
| Ký với tư cách công ty | `company-signing/page.tsx` (`sign`) | `/company-signing/{id}/sign` | `InternalSigningService.SignCompany` |
| Khách gửi OTP để xem và ký | `portal-signing-panel.tsx` (`requestOtp`) | `/signing/{reviewId}/otp/request` | `CustomerSigningService.RequestPortalOtp` |
| Khách xác minh OTP | `portal-signing-panel.tsx` (`verifyOtp`) | `/signing/{reviewId}/otp/verify` | `CustomerSigningService.VerifyPortalOtp` |
| Khách ký hợp đồng | `portal-signing-panel.tsx` (`sign`) | `/signing/{reviewId}/sign` | `CustomerSigningService.PortalSign` |
| Theo dõi ký, `/workspace/contracts/signing` | `contracts/signing/page.tsx` | `/contract-signing-monitor` | `InternalRepository.SigningMonitor` |
| Chi tiết ký, `/workspace/contracts/signing/{id}` | `contracts/signing/[id]/page.tsx` | `/contract-signing-monitor/{id}` | `InternalRepository.SigningMonitorDetail` |

- **Đóng chữ ký vào PDF:** `InternalSigningService.StampAll`, vị trí ký tìm ở `SigningSlots`, vẽ PDF ở `ElectronicSigningPdfService.cs`.
- **Ảnh chữ ký:** phải là PNG tối đa 1 MB, `UploadedImages.SignaturePng`.
- **Ký xong:** tính hạn thanh toán (`PaymentDueDates.OnSigned`), gửi email (`CustomerContractMailer.Send`).
- **Bảng:** `CONTRACT_ELECTRONIC_SIGNATURE`, `CONTRACT_CUSTOMER_OTP_CHALLENGE`, `CONTRACT_PHONE_VERIFY`, `CONTRACT_DOCUMENT_FILES`, `FILE_STORAGE`.
- **Test:** `ElectronicSigningPdfServiceTests.cs`, `SigningSlotsTests.cs`.

### 4.12 Ký giấy và bản scan của hợp đồng trong hệ thống

Danh sách `/workspace/signed-contracts` (`contract-list.tsx`), chi tiết `/workspace/signed-contracts/{documentId}` (`contract-paper-signing-page.tsx`, `signed-evidence-panel.tsx`). Web gọi API qua `services/scans/signed-scans/api.ts`.

| Bấm gì | File trên màn hình | API | Hàm backend |
|---|---|---|---|
| Danh sách Bản ký giấy, `/workspace/signed-contracts` | `contract-list.tsx` | `/contract-documents` | `SignedEvidenceService.PageContractsAsync` |
| In hợp đồng (PDF) | `signed-evidence-panel.tsx`, `review-panel.tsx` (`printContract`) | `/contract-drafts/{id}/print-pdf` | `InternalSigningService.PrintPdf` |
| Tải bản scan lên | `signed-evidence-forms.tsx` | `/contract-documents/{documentId}/signed-evidence` | `SignedEvidenceService.UploadAsync` |
| Xác nhận hợp lệ | `signed-evidence-card.tsx` | `/signed-evidence/{evidenceId}/accept` | `SignedEvidenceService.AcceptAsync` |
| Không hợp lệ | `signed-evidence-card.tsx` | `/signed-evidence/{evidenceId}/reject` | `SignedEvidenceService.RejectAsync` |
| Số bản giấy gửi và nhận lại | `paper-copies-card.tsx` | `/contract-documents/{documentId}/paper-copies` | `SignedEvidenceService.SetPaperCopiesAsync` |
| Các bước ký giấy | `signed-evidence-panel.tsx` | `/contract-documents/{documentId}/paper-steps` | `SignedEvidenceService.SetPaperStepAsync` |
| Từ khóa của bản scan | `scan-keywords-section.tsx`, `add-keyword-dialog.tsx` | `/signed-evidence/{evidenceId}/keywords` | `SignedEvidenceService.AddKeywordAsync` |
| Gửi bản scan qua email | `scan-actions.tsx` | `/signed-evidence/{evidenceId}/email` | `ScanEmailService.SendEvidenceAsync` |
| Tìm hợp đồng, `/workspace/signed-contracts/search` | `scan-search.tsx` | `/signed-evidence/browse` | `ScanSearchService.BrowseAsync` |

- **Các nút trên thẻ bản scan** đều gọi API từ file cha `signed-evidence-panel.tsx` (`signedEvidenceApi`).
- **Tìm hợp đồng** gồm cả hợp đồng ký điện tử, không có bản scan: `OnlineContractSearch`.
- **Kiểm tra số bản giấy:** `PaperCopyPolicy.Problem`. **Báo bản scan trùng hoặc gần giống bản đã có:** `ScanSimilarity.CheckAsync`.
- **Bảng:** `CONTRACT_SIGNED_EVIDENCE`, `CONTRACT_SCAN_KEYWORD`, `FILE_STORAGE`, `FILE_ENCRYPTION_KEY`.
- **Test:** `SignedEvidenceContractsTests.cs`, `PaperCopyPolicyTests.cs`, `ScanSimilarityTests.cs`.

### 4.13 Hợp đồng giấy cũ đem scan

Danh sách `/workspace/scanned-contracts` (`scanned-contracts-page.tsx`), chi tiết `/workspace/scanned-contracts/jobs/{jobId}` (`scanned-job-page.tsx`). Web gọi API qua `services/scans/scanned-contracts/index.ts`.

| Bấm gì | API | Hàm backend |
|---|---|---|
| Tải lên | `/scanned-contracts/batches` | `ScannedContractService.UploadBatchAsync` |
| Đọc lại chữ | `/scanned-contracts/jobs/{jobId}/retry` | `ScannedContractService.RetryAsync` |
| Tạo hợp đồng từ bản scan | `/scanned-contracts/jobs/{jobId}/confirm` | `ScannedContractService.ConfirmAsync` |
| Xóa bản scan | `/scanned-contracts/jobs/{jobId}` | `ScannedContractService.DeleteJobAsync` |
| Nhãn (`scan-labels.tsx`) | `/scanned-contracts/labels`, `/scanned-contracts/jobs/{jobId}/labels` | `ScannedContractService.SetJobLabelsAsync` |
| Gửi email | `/scanned-contracts/jobs/{jobId}/email` | `ScanEmailService.SendScannedJobAsync` |

**Quét thẳng từ máy scan** (`device-scanner.tsx`), có hai đường:

- Qua backend: `/network-scanner` → `NetworkScanners.cs`, `EsclScanner.cs`.
- Qua máy đang mở web: `SystemAdmin/app/api/local-scanner/route.ts` → chương trình `SystemAdmin/tools/ScanBridge/` (phải build trước, xem README trong đó).

**Đọc chữ (OCR):** `ScanKeywordJobWorker` lấy việc trong `OCR_JOB` → `ScanKeywordJobRunner.RunNextAsync` → `TesseractScanOcrEngine.RecognizeAsync` → `ContractScanKeywordReader` → `ContractScanKeywordExtractor`. Muốn sửa cách nhận ra số hợp đồng, mã số thuế, số điện thoại thì sửa ở `ContractScanKeywordExtractor.cs`.

- **Bảng:** `OCR_BATCH`, `OCR_JOB`, `CONTRACT_SCAN_KEYWORD`, `SCAN_LABEL`, `SCAN_LABEL_FILE`, `CONTRACTS`, `CONTRACT_TYPES`.
- **Test:** `ContractScanKeywordExtractorTests.cs`, `ContractScanKeywordReaderTests.cs`, `ScanHardeningTests.cs`, `NetworkScannerTests.cs`.

### 4.14 Key mở file mã hóa

File scan được mã hóa, muốn xem phải nhập key riêng của mình.

| Bấm gì | File trên màn hình | API | Hàm backend |
|---|---|---|---|
| Nhân viên đặt, đổi key, `/workspace/my-key` | `my-key-page.tsx` | `/encryption-keys/me`, `/encryption-keys/me/change`, `/encryption-keys/me/code` | `FileKeyOwnerService.SetAsync`, `FileKeyOwnerService.ChangeAsync`, `FileKeyOwnerService.SendCodeAsync` |
| Quản lý key, `/workspace/encryption-keys` | `encryption-keys-page.tsx` | `/encryption-keys` | `FileProtectionService.ListKeysAsync` |
| Thu hồi | `encryption-keys-page.tsx` | `/encryption-keys/{employeeId}/revoke` | `FileProtectionService.RevokeKeyAsync` |
| Mở lại tệp cũ | `encryption-keys-page.tsx` (`recover`) | `/encryption-keys/{employeeId}/recover-files` | `FileProtectionService.RecoverFilesAsync` |
| Khách đặt, đổi key, `/portal/file-key` | `Frontend/app/portal/file-key/page.tsx` | `/file-key`, `/file-key/change`, `/file-key/code` | `CustomerScanService.SetKeyAsync`, `CustomerScanService.ChangeKeyAsync`, `CustomerScanService.SendKeyCodeAsync` |

- **Luật đặt key:** backend `FileKeyPolicy.Problem`, web `file-key-policy.ts`, sửa phải sửa cả hai.
- **Mã hóa:** `FileCrypto.cs`. Mở file: `FileProtectionService.OpenAsync`. Ai được xem: `FileReaderScope`. Nhập sai nhiều lần bị khóa: `FileKeyAttemptTracker`.
- **Lệnh khôi phục chạy tay:** `RecoveryCommands.cs`.
- **Bảng:** `EMPLOYEE_ENCRYPTION_KEY`, `CUSTOMER_ENCRYPTION_KEY`, `FILE_ENCRYPTION_KEY`, `CUSTOMER_FILE_KEY`, `SCAN_SERVER_KEY`.
- **Test:** `FileCryptoTests.cs`, `FileKeyOwnerTests.cs`, `ScanRecoveryTests.cs`.

### 4.15 Khách: bản scan và kho lưu trữ riêng

| Bấm gì | File và hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Bản scan của tôi, `/portal/scans` | `Frontend/app/portal/scans/page.tsx` | `/scans` | `CustomerScanService.ListAsync` |
| Lưu bản scan | `upload` | `/scans/contracts/{documentId}/scans` | `CustomerScanService.UploadAsync` |
| Kho lưu trữ, `/portal/vault` | `Frontend/app/portal/vault/page.tsx` | `/vault` | `CustomerVaultService.ListAsync` |
| Lưu vào kho | `upload` | `/vault` | `CustomerVaultService.UploadAsync` |
| Sửa ghi chú, thư mục, hạn | `saveEdit` | `/vault/{id}` | `CustomerVaultService.UpdateAsync` |
| Bỏ vào thùng rác, khôi phục, xóa hẳn | `remove`, `restore`, `purge` | `/vault/{id}`, `/vault/{id}/restore`, `/vault/trash/{id}` | `CustomerVaultService.TrashAsync`, `CustomerVaultService.RestoreAsync`, `CustomerVaultService.PurgeAsync` |
| Gửi email | `send` | `/vault/{id}/email` | `CustomerVaultService.EmailAsync` |

- Khách thấy được bản scan nào: `CustomerScans.ForCustomerAsync`.
- Giới hạn dung lượng, số ngày trong thùng rác: các hằng số đầu `CustomerVaultService` (`LimitBytes`, `MaxFileBytes`, `TrashDays`).
- Tìm trong kho phải sửa cả ba nơi: `VaultSearch.cs`, `vault-search.tsx`, `vault_search.dart`.
- **Bảng:** `CUSTOMER_VAULT_FILE`, `CUSTOMER_VAULT_KEYWORD`, `FILE_STORAGE`. **Test:** `VaultSearchTests.cs`.

### 4.16 Sau khi ký: thanh toán, bàn giao

Màn `/workspace/contracts/after-signing`, file `after-signing/page.tsx`, các nút nằm trong `payment-state.tsx`.

| Bấm gì | Hàm trên màn hình | API | Hàm backend |
|---|---|---|---|
| Mở danh sách | | `/contract-after-signing` | `ContractAfterSigningService.List` |
| Xác nhận và báo Sale | `ConfirmPayment` | `/signed-contracts/{documentId}/versions/{versionId}/payments/{installmentId}/confirm` | `CustomerSigningService.ConfirmSignedPayment` |
| Ghi nhận bàn giao/nghiệm thu | `HandoverForm` | `/signed-contracts/{documentId}/versions/{versionId}/handover` | `ContractAfterSigningService.RecordHandover` |
| Xem PDF đã ký | `signed-pdf.tsx` | `/signed-contracts/{documentId}/versions/{versionId}/pdf` | `CustomerSigningService.InternalFinalDocument` |

- **Tính hạn trả, quá hạn:** `PaymentDueDates` và `PaymentState`.
- **Ngày bàn giao** nằm trong từng đợt thanh toán, lịch sử sửa nằm trong `AUDIT_LOG`. Bảng `CONTRACT_HANDOVER_RECORD` chưa dùng.
- **Bảng:** `CONTRACT_PAYMENT_MILESTONE`, `AUDIT_LOG`. **Test:** `ContractAfterSigningTests.cs`.

### 4.17 Yêu cầu hỗ trợ (ticket)

Phía nhân viên: danh sách `/workspace/support-tickets`, chi tiết `/workspace/support-tickets/{id}`. Phía Sếp: `/workspace/customer-tickets`, `/workspace/customer-tickets/{id}`. Web gọi API qua `internal-ticket-api.ts` (`ticketApi`).

| Bấm gì | File và hàm trên màn hình | API | Hàm backend (`SupportTicketService`) |
|---|---|---|---|
| Danh sách | `support-tickets/page.tsx`, `ticket-list.tsx` | `/tickets` | `GetPageForAdminAsync` (web, có tham số page), `GetAllForAdminAsync` (app, không có page) |
| Phân công | `support-tickets/[id]/page.tsx` (`handleAssignToStaff`) | `/tickets/{id}/assign` | `AssignToStaffAsync` |
| Chuyển phòng ban | `ticket-transfer.tsx` | `/tickets/{id}/transfer` | `TransferToDepartmentAsync` |
| Gửi Trưởng phòng | `handleStaffSendToHead` | `/tickets/{id}/staff-complete` | `StaffCompleteAsync` |
| Gửi kết quả và đóng yêu cầu | `handleSendResultToCustomer` | `/tickets/{id}/resolve` | `HeadResolveAsync` |
| Sếp xem | `customer-tickets/page.tsx`, `customer-ticket.tsx` | `/director/tickets` | `GetPageForDirectorAsync` |
| Xem ảnh đính kèm | `ticket-info.tsx` | `/tickets/{id}/images/{imageId}`, `/director/tickets/{id}/images/{imageId}`, khách `/support/tickets/{id}/images/{imageId}` | `GetByIdAsync`, `GetByIdForDirectorAsync`, `GetByIdForCustomerAsync` (kiểm tra được xem yêu cầu), rồi hàm TicketImage trong InternalHost.Tickets.cs đọc ảnh |
| Sếp xóa yêu cầu | `customer-ticket.tsx` | `/director/tickets/{id}/delete` | `DeleteByDirectorAsync` |
| Khách xem danh sách, `/portal/support` | `Frontend/app/portal/support/page.tsx` | `/support/tickets` | `GetAllForTenantAsync` |
| Khách gửi yêu cầu, `/portal/support/create` | `Frontend/app/portal/support/create/page.tsx` (`handleSubmit`) | `/support/tickets` | `CreateCustomerTicketAsync` |
| Khách xem chi tiết, `/portal/support/{id}` | `Frontend/app/portal/support/[id]/page.tsx` | `/support/tickets/{id}` | `GetByIdForCustomerAsync` |
| Khách mở lại yêu cầu | `ticket-reopen.tsx` | `/support/tickets/{id}/reopen` | `ReopenByCustomerAsync` |

Service chia theo việc:

| File | Việc |
|---|---|
| `SupportTicketService.Queries.cs` | Danh sách, chi tiết |
| `SupportTicketService.Images.cs` | Lưu ảnh đính kèm thành file riêng, đọc từng ảnh |
| `SupportTicketService.Creation.cs` | Khách tạo yêu cầu |
| `SupportTicketService.Assignment.cs` | Phân công, chuyển phòng |
| `SupportTicketService.Resolution.cs` | Báo cáo, trả kết quả, mở lại, đổi trạng thái, xóa |
| `SupportTicketService.Notifications.cs` | Chuông báo của nhân viên và khách |
| `SupportTicketService.Emails.cs` | Gửi email, mẫu ở `SupportTicketEmailTemplate.cs` |
| `SupportTicketService.Access.cs` | Ai được làm gì |
| `SupportTicketService.Storage.cs` | Đọc và lưu |

- **Lưu ở hai nơi:** database và file support-tickets-store.json trên máy chạy backend. Sửa cách lưu thì xem cả hai trong `SupportTicketService.Storage.cs`.
- **Ảnh đính kèm:** tối đa 3 ảnh, mỗi ảnh 5 MB, `UploadedImages.SupportImages`. Mỗi ảnh là một file trong kho (`IFileStore`, thư mục support-images) và một dòng `TICKET_ATTACHMENTS`; API trả địa chỉ ảnh, không trả nội dung ảnh. Yêu cầu cũ còn ảnh nằm thẳng trong support-tickets-store.json vẫn xem được.
- **Trang chi tiết tự tải lại** qua `use-visible-polling.ts`, dừng khi tab bị ẩn.
- **Bảng:** `TICKET_SUPPORT`, `TICKET_SUPPORT_EMPLOYEE`, `TICKET_MESSAGE`, `TICKET_ATTACHMENTS`, `TICKET_HISTORY`.
- **Test:** `DirectorTicketTests.cs`, `TicketDepartmentTransferTests.cs`, `SupportTicketEmailTests.cs`, `TicketSaveFailureTests.cs`, `UploadedImagesTests.cs`.

### 4.18 Chuông thông báo

| Chuông | File | API | Hàm backend |
|---|---|---|---|
| Nhân viên, hợp đồng | `notification-bell.tsx` | `/contract-notifications`, `/contract-notifications/{id}/read` | `ContractNotificationFeed.List`, `ContractNotificationFeed.MarkRead` |
| Nhân viên, yêu cầu hỗ trợ | `notification-bell.tsx`, `internal-notification-api.ts` | `/tickets/notifications` | `SupportTicketService.GetAdminNotificationsAsync` |
| Khách, hợp đồng | `customer-notification-bell.tsx` | `/contract-notices` | `CustomerPortalRepository.Notices` |
| Khách, yêu cầu hỗ trợ | `customer-notification-bell.tsx`, `portal-notification-api.ts` | `/notifications` | `SupportTicketService.GetCustomerNotificationsAsync` |

Thông báo hợp đồng được tạo ở `ReviewData.Notify` (`ContractReviewRepository.cs`). **Bảng:** `NOTIFICATION`, `NOTIFICATION_RECIPIENT`.

### 4.19 Khung màn hình và menu

| Muốn sửa | File |
|---|---|
| Menu web nhân viên, mục nào ai thấy | `internal-nav.ts` |
| Khung, thanh bên web nhân viên | `internal-shell.tsx` |
| Menu web khách | `portal-header.tsx` |
| Màu, thẻ, nút dùng chung | `internal-theme.tsx`, `internal-theme.module.css`, `workspace.module.css` |
| Tìm, lọc, sắp xếp danh sách | `list-tools.tsx`, phân trang `list-pager.tsx` (nhân viên), `pager.tsx` và `contract-list-pager.tsx` (khách) |
| Danh sách do backend chia trang: khách hàng, theo dõi ký, bản ký giấy, yêu cầu hỗ trợ | web `server-list.tsx` (`useServerList`), backend `ListPaging.cs` (`ListPaging`: tìm không dấu, xếp, cắt 10 dòng), lọc loại khách `PartySnapshots.cs` |
| Tên ứng dụng | `application-branding.json` |

## 5. App điện thoại

Đăng nhập ở `login_page.dart`, phiên ở `session.dart` (`SessionService.signIn`). App tự nhận nhân viên hay khách, `home_page.dart` chọn màn tương ứng.

| Màn | File và class | API gọi qua |
|---|---|---|
| Nhân viên: bản scan | `scanned_contracts_page.dart` (`StaffScanHome`, `ScannedContractsView`, `ScannedJobPage`) | `scanned_contract_api.dart` |
| Nhân viên: bản ký giấy | `staff_scan_page.dart` (`StaffScanPage`, `StaffScanDetailPage`) | `signed_scan_api.dart` |
| Yêu cầu hỗ trợ (cả hai bên) | `tickets_page.dart` (`TicketsPage`, `CreateTicketPage`, `TicketDetailPage`) | `staff_ticket_api.dart`, `customer_scan_api.dart` |
| Khách: hợp đồng và bản scan | `signed_contract_list_page.dart`, `signed_contract_detail_page.dart` | `customer_scan_api.dart` |
| Khách: chụp bản scan | `customer_contract_scan_capture_page.dart` | `customer_scan_api.dart` |
| Khách: kho lưu trữ | `customer_vault_page.dart` | `customer_scan_api.dart` |
| Máy ảnh chụp giấy tờ | `document_camera_page.dart`, `scan_camera_controls.dart` | |
| Xem lại, cắt, xoay, lọc màu | `scan_review_page.dart` | |
| Xuất PDF, chia sẻ | `scan_export_sheet.dart`, `scan_file_actions.dart`, `searchable_pdf.dart` | `/scans/searchable-pdf` |

Xử lý ảnh trong `flutter/lib/utils/`:

| Việc | File |
|---|---|
| Tìm mép giấy | `paper_detector.dart`, `paper_cv.dart`, `receipt_edges.dart` |
| Nắn thẳng | `scan_alignment.dart`, `book_crop.dart` |
| Làm rõ chữ, lọc màu | `document_enhancement.dart`, `scan_filters.dart` |
| Chiều đọc | `reading_orientation.dart` |
| Kiểm tra ảnh mờ | `scan_quality.dart` |
| Ghép PDF | `scan_pdf_builder.dart` |

Địa chỉ backend của app: `app_config.dart`. Màu và giao diện: `app_colors.dart`, `app_theme.dart`, `app_ui.dart`.

## 6. Muốn sửa kiểm tra dữ liệu thì sửa ở đâu

Kiểm tra trên web chỉ để báo lỗi sớm. Backend mới là nơi quyết định. **Sửa luật thì sửa cả hai bên**, nếu không web cho qua mà backend báo lỗi, hoặc ngược lại.

| Luật | Web | Backend | App |
|---|---|---|---|
| Ô bắt buộc, ngày hiệu lực, lịch thanh toán của hợp đồng | `draft-validation.ts` (`draftIssues`, `fieldRequired`, `paymentSummary`) | `DraftValidation`, `DraftCompletionPolicy`, `InternalDraftPolicy` | |
| Đủ thông tin mới được gửi khách | `draft-validation.ts` (`sendIssues`) | `DraftValidation.SendIssues` | |
| Loại văn bản nào cần phần nào | `document-rules.ts` | `DocumentRules` | |
| Tính tiền, VAT, chiết khấu | `draft-money.ts` | `InternalDraftPolicy.LineAmounts`, `InternalDraftPolicy.VatRate` | |
| Đọc số thành chữ | `money-words.ts` | `VietnameseMoneyTextFormatter.cs` | |
| Độ dài ghi chú (4000) | `note-limits.ts` | `NoteLimits` | `note_limits.dart` |
| Khách hàng, sản phẩm, phòng ban | `maxLength` trong `catalog-dialogs.tsx`, `customer-create-fields.tsx` | `CatalogRules` | |
| Mật khẩu nhân viên | `change-password.tsx`, `profile-page.tsx` | `EmployeeAdminRules` | |
| Mật khẩu khách | `Frontend/app/portal/change-password/page.tsx`, `Frontend/app/portal/forgot-password/page.tsx` | `CustomerPasswordRules` | |
| Key mở file | `file-key-policy.ts`, `Frontend/app/portal/file-key/page.tsx` | `FileKeyPolicy` | |
| Số điện thoại, email | | `PhoneNumber`, `ReviewLink.IsValidEmailAddress` | |
| Hạn link báo giá | `quotations/[id]/page.tsx` (`getLinkExpiryError`) | `QuotationReviewLinkPolicy` | |
| Số bản giấy | `paper-copies-card.tsx` | `PaperCopyPolicy` | |
| Ảnh tải lên | `Frontend/app/portal/support/create/page.tsx` | `UploadedImages` | `tickets_page.dart` |
| Được sửa, gửi, trả lời khi nào | | `ContractReviewPolicy` | |
| Quy tắc số hợp đồng | `number-rule.tsx` | `ContractNumberRules.Save` | |

Tăng độ dài một ô thì còn phải tăng độ dài cột trong database. Viết file SQL mới trong `Artifacts/Database/Master/` (xem `038-notes-4000.sql`) và sửa `MasterDbContext.cs`.

Backend báo lỗi bằng `InternalAppException` (kèm mã lỗi), `ArgumentException` (dữ liệu sai) hoặc `DraftValidationException` (kèm vị trí ô sai để web nhảy tới, hàm `focusIssue`).

## 7. Quyền

- **Danh sách quyền của một người** nạp trong `InternalRepository.GetUser`. Các tên gọn như `CanWrite`, `CanCheck`, `CanApprove` khai báo ở `InternalUser` (`InternalContracts.cs`).
- **Chặn cả nhóm API:** `Screen` và `PermissionGroup` trong `InternalHost.cs`, `ScanEndpoints.cs` cho phần scan.
- **Ẩn hiện menu trên web:** `internal-nav.ts`, `contract-tabs.tsx`. Ẩn menu không thay cho việc chặn ở backend.

| Quyền | Ý nghĩa |
|---|---|
| `draft.write` | Soạn hợp đồng, báo giá |
| `draft.manage.all` | Xem và quản lý hợp đồng của mọi người |
| `contract.check` | Hành chính duyệt |
| `contract.approve` | Sếp ký |
| `template.manage` | Mẫu và loại văn bản |
| `customer.manage`, `customer.manage.all` | Khách của mình, khách của mọi người |
| `employee.manage`, `department.manage` | Nhân viên, phòng ban |
| `ticket.handle`, `ticket.manage.all`, `ticket.oversee` | Xử lý, quản lý, giám sát yêu cầu hỗ trợ |
| `contract.signed_evidence.view`, `contract.signed_evidence.upload`, `contract.signed_evidence.review` | Bản ký giấy: xem, tải lên, xác nhận |
| `contract.scanned.view`, `contract.scanned.upload`, `contract.scanned.confirm` | Hợp đồng giấy cũ: xem, tải lên, tạo hợp đồng |
| `system.encryption_key.manage` | Quản lý key của nhân viên |

## 8. Việc chạy nền, email, SMS, file

**Chạy nền**, tự khởi động cùng backend:

| Class | Việc |
|---|---|
| `ContractExpiryReminderWorker` | 6 giờ một lần: nhắc hợp đồng sắp hết hạn (`ContractExpiryReminders.SendDue`), báo quá hạn nhận lại bản giấy (`PaperReturnReminders.SendDue`) |
| `SmsOutboxWorker` | Gửi SMS đang chờ trong `SMS_OUTBOX` |
| `ScanKeywordJobWorker` | Đọc chữ các bản scan đang chờ |
| `CustomerVaultOcrQueue` | Đọc chữ tài liệu trong kho của khách |
| `CustomerVaultMaintenance` | Dọn thùng rác, nhắc tài liệu của khách sắp hết hạn |
| `ScanEmailQueue` | Gửi bản scan qua email |

**Email**, tất cả đi qua `SmtpEmailTransport.SendAsync`:

| Email | File |
|---|---|
| Link xem hợp đồng, báo giá | `ReviewLinkMailer.cs` |
| Mã OTP mở link | `CustomerOtpMailer.cs`, mẫu `CustomerOtpEmailTemplate.cs` |
| Hợp đồng đã ký, tài khoản khách | `CustomerContractMailer.cs` |
| Chào khách mới | `CustomerWelcomeMailer.cs` |
| Yêu cầu hỗ trợ | `SupportTicketEmailTemplate.cs` |

**SMS:** `SmsGateSmsSender` hoặc `EsmsSmsSender`, chọn trong `InternalHost.cs` theo cấu hình. Cả hai tắt thì dùng `FakeSmsSender`, không gửi thật. OTP ký hợp đồng đi qua `SmsGateSigningOtpSender`.

**File:** `InternalTemplateStorage` lưu Word và PDF hợp đồng, mã hóa bằng `ContractFileCipher`. `LocalFileStore` lưu bản scan, mã hóa bằng `FileProtectionService`.

**Cấu hình:** `appsettings.json` chứa phần không bí mật. Mật khẩu nằm trong `.env` và file cấu hình riêng trên từng máy, không đưa lên git.

## 9. Các bảng trong database

Tên cột khai báo trong `MasterDbContext.cs` và `MasterDbContext.Scans.cs`. Script tạo, sửa bảng ở `Artifacts/Database/Master/`, chạy theo số thứ tự.

| Nhóm | Bảng |
|---|---|
| Hợp đồng | `CONTRACT_DOCUMENTS`, `CONTRACT_VERSION`, `CONTRACT_DYNAMIC_VALUES`, `CONTRACT_TERM`, `CONTRACT_DOCUMENT_ITEMS`, `CONTRACT_DOCUMENT_RELATION`, `CONTRACT_DOCUMENT_FILES`, `CONTRACT_PAYMENT_MILESTONE` |
| Mẫu và số | `CONTRACT_TEMPLATE`, `CONTRACT_TEMPLATE_FIELDS`, `CONTRACT_FORMAT_SETTING`, `DOCUMENT_CATEGORY`, `CONTRACT_NUMBER_COUNTER`, `CONTRACT_NUMBER_RULE` |
| Duyệt và khách xem | `APPROVAL_WORKFLOW`, `CONTRACT_APPROVAL_REQUEST`, `CONTRACT_REVIEW_REQUEST`, `CONTRACT_ACCESS_LINK`, `CONTRACT_NEGOTIATION_COMMENT` |
| Ký | `CONTRACT_ELECTRONIC_SIGNATURE`, `CONTRACT_CUSTOMER_OTP_CHALLENGE`, `CONTRACT_PHONE_VERIFY`, `CONTRACT_SIGNED_EVIDENCE` |
| Scan | `OCR_BATCH`, `OCR_JOB`, `CONTRACT_SCAN_KEYWORD`, `SCAN_LABEL`, `SCAN_LABEL_FILE`, `CONTRACTS`, `CONTRACT_TYPES` |
| File và key | `FILE_STORAGE`, `FILE_ENCRYPTION_KEY`, `EMPLOYEE_ENCRYPTION_KEY`, `CUSTOMER_ENCRYPTION_KEY`, `CUSTOMER_FILE_KEY`, `SCAN_SERVER_KEY` |
| Khách hàng | `CUSTOMER`, `CUSTOMER_BUSINESS`, `CUSTOMER_VAULT_FILE`, `CUSTOMER_VAULT_KEYWORD` |
| Nhân viên và quyền | `EMPLOYEE`, `DEPARTMENT`, `EMPLOYEE_DEPARTMENT`, `EMPLOYEE_ROLE`, `SYSTEM_ROLE`, `SYSTEM_PERMISSION`, `SYSTEM_PERMISSION_DEPENDENCY`, `SYSTEM_ROLE_PERMISSION` |
| Hỗ trợ | `TICKET_SUPPORT`, `TICKET_SUPPORT_EMPLOYEE`, `TICKET_MESSAGE`, `TICKET_ATTACHMENTS`, `TICKET_HISTORY` |
| Thông báo, SMS, nhật ký | `NOTIFICATION`, `NOTIFICATION_RECIPIENT`, `SMS_OUTBOX`, `SMS_PROVIDER_CALLBACK`, `AUDIT_LOG` |
| Sản phẩm | `PRODUCTS`, `CATEGORIES`, `SERVICES`, `SERVICE_TYPES` |
| Có trong database nhưng code hiện không đọc ghi, trừ khi xóa hẳn hợp đồng | `CONTRACT_HANDOVER_RECORD`, `CONTRACT_CHECKLIST`, `INVOICE`, `INVOICE_PROMOTION_DETAIL`, `PAYMENT`, `APPROVAL_WORKFLOW_STEP`, `CUSTOMER_INTERACTION`, `SYSTEM_PERMISSION_GROUP`, `PLAN`, `PLAN_VERSION`, `PACKAGE_LEVEL`, `PACKAGE_LEVEL_CONVERSION_RATE`, `PACKAGE_LEVEL_PERMISSION`, `PROMOTION`, `PROMOTION_CUSTOMER_USAGE`, `PROMOTION_PLAN`, `PROMOTION_SAAS_TYPE`, `SAAS_TYPE`, `SAAS_PERMISSION`, `SAAS_PERMISSION_DEPENDENCY`, `SAAS_PERMISSION_GROUP`, `TENANT`, `TENANT_DATABASE` |

`AUDIT_LOG` ghi ai làm gì lúc nào, xem ở đây trước khi điều tra một thay đổi lạ.

## 10. Khi nào phải sửa bản đồ này

| Bạn sửa gì | Bản đồ |
|---|---|
| Sửa bên trong một hàm, sửa chữ, màu, lỗi nhỏ | Không cần sửa |
| Đổi tên hoặc chuyển chỗ file, hàm có ghi trong bản đồ | Sửa tên ở dòng đó |
| Nút gọi sang API hoặc hàm khác | Sửa dòng của nút đó |
| Thêm màn hình, bảng, nút quan trọng | Thêm một dòng |
| Thêm, xóa, đổi địa chỉ API | Mục 11 tự viết lại bằng lệnh dưới đây |
| Đổi đường đi của hợp đồng hoặc luật kiểm tra | Sửa mục 3 hoặc mục 6 |

Sửa bản đồ **trong cùng commit** với code. Trước khi commit, chạy trong thư mục `Source`:

```powershell
node scripts/check-code-map.mjs           # báo chỗ bản đồ sai hoặc thiếu
node scripts/check-code-map.mjs --write   # viết lại danh sách API ở mục 11
```

`.\scripts\format.ps1 -Check` cũng chạy luôn phần kiểm tra này.

Lệnh kiểm tra phát hiện được:

- file, hàm, địa chỉ, bảng có trong bản đồ nhưng không còn trong code;
- hàm đã chuyển sang file khác, API đã đổi sang gọi hàm backend khác;
- màn hình, bảng, API mới chưa có trong bản đồ.

Nó **không** biết được nút trên màn hình đã đổi sang gọi API khác, hay lời giải thích đã sai. Hai việc đó người sửa và người review phải tự xem.

Bản đồ và code khác nhau thì **tin code**, rồi sửa lại bản đồ.

## 11. Danh sách toàn bộ API

Phần này do lệnh trên tự sinh từ code. Tên trong cột cuối là interface thì tra class thật ở mục 1.

<!-- API: tự sinh, đừng sửa tay -->

### CustomerPortalEndpoints.cs (61 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/customer/auth/csrf` | ngay trong file |
| POST | `/api/customer/auth/login` | `ICustomerPortalRepository.Login` |
| POST | `/api/customer/auth/forgot-password` | `CustomerProfileService.ForgotPasswordAsync` |
| POST | `/api/customer/auth/reset-password` | `CustomerProfileService.ResetPasswordAsync`, `ICustomerPortalRepository.Get` |
| POST | `/api/customer/link/status` | `ICustomerPortalRepository.OpenLink` |
| POST | `/api/customer/link/otp` | `ReviewLinkOtp.Issue`, `ICustomerPortalRepository.OpenLink` |
| POST | `/api/customer/link/verify` | `ICustomerPortalRepository.OpenLink`, `ReviewLinkOtp.Verify`, `ICustomerPortalRepository.RecordLinkVerified` |
| GET | `/api/customer/auth/me` | ngay trong file |
| POST | `/api/customer/auth/logout` | ngay trong file |
| POST | `/api/customer/auth/change-password` | `ICustomerPortalRepository.ChangePassword`, `ICustomerPortalRepository.Get` |
| GET | `/api/customer/scans` | `CustomerScanService.ListAsync` |
| GET | `/api/customer/scans/contracts` | `SignedEvidenceService.ListContractsForCustomerAsync` |
| POST | `/api/customer/scans/contracts/{documentId}/scans` | `CustomerScanService.UploadAsync` |
| POST | `/api/customer/scans/searchable-pdf` | `IScanSearchablePdfMaker.MakeAsync` |
| GET | `/api/customer/scans/{fileId}/file` | `CustomerScanService.OpenAsync` |
| GET | `/api/customer/vault` | `CustomerVaultService.ListAsync` |
| GET | `/api/customer/vault/categories` | `CustomerVaultService.CategoriesAsync` |
| GET | `/api/customer/vault/usage` | `CustomerVaultService.UsageAsync` |
| POST | `/api/customer/vault` | `CustomerVaultService.UploadAsync` |
| PUT | `/api/customer/vault/{id}` | `CustomerVaultService.UpdateAsync` |
| DELETE | `/api/customer/vault/{id}` | `CustomerVaultService.TrashAsync` |
| POST | `/api/customer/vault/{id}/restore` | `CustomerVaultService.RestoreAsync` |
| DELETE | `/api/customer/vault/trash/{id}` | `CustomerVaultService.PurgeAsync` |
| POST | `/api/customer/vault/{id}/keywords` | `CustomerVaultService.AddKeywordAsync` |
| DELETE | `/api/customer/vault/{id}/keywords/{keywordId}` | `CustomerVaultService.RemoveKeywordAsync` |
| GET | `/api/customer/vault/{id}/file` | `CustomerVaultService.OpenAsync` |
| POST | `/api/customer/vault/{id}/reread` | `CustomerVaultService.RereadAsync` |
| POST | `/api/customer/vault/{id}/email` | `CustomerVaultService.EmailAsync` |
| GET | `/api/customer/file-key` | `CustomerScanService.KeyStatusAsync` |
| POST | `/api/customer/file-key/code` | `CustomerScanService.SendKeyCodeAsync` |
| POST | `/api/customer/file-key` | `CustomerScanService.SetKeyAsync` |
| POST | `/api/customer/file-key/change` | `CustomerScanService.ChangeKeyAsync` |
| GET | `/api/customer/profile` | `CustomerProfileService.GetAsync` |
| POST | `/api/customer/profile/email/code` | `CustomerProfileService.SendEmailCodeAsync` |
| POST | `/api/customer/profile/email` | `CustomerProfileService.ConfirmEmailAsync` |
| GET | `/api/customer/signing/{reviewId}` | `ICustomerSigningService.PortalState` |
| POST | `/api/customer/signing/{reviewId}/otp/request` | `ICustomerSigningService.RequestPortalOtp` |
| POST | `/api/customer/signing/{reviewId}/otp/verify` | `ICustomerSigningService.VerifyPortalOtp` |
| GET | `/api/customer/signing/{reviewId}/document` | `ICustomerSigningService.PortalDocument` |
| GET | `/api/customer/signing/{reviewId}/final-document` | `ICustomerSigningService.PortalFinalDocument` |
| POST | `/api/customer/signing/{reviewId}/sign` | `ICustomerSigningService.PortalSign` |
| GET | `/api/customer/reviews` | `ICustomerPortalRepository.Reviews` |
| GET | `/api/customer/contract-notices` | `ICustomerPortalRepository.Notices` |
| GET | `/api/customer/reviews/{id}/word` | `ICustomerPortalRepository.Review`, `InternalWordTemplates.CustomerWord`, `QuotationDocumentService.CustomerFile` |
| GET | `/api/customer/reviews/{id}/document` | ngay trong file |
| GET | `/api/customer/reviews/{id}` | `ICustomerPortalRepository.Review` |
| POST | `/api/customer/reviews/{id}/comments` | `ICustomerPortalRepository.Comment` |
| PUT | `/api/customer/reviews/{id}/comments/{commentId}` | `ICustomerPortalRepository.EditComment` |
| DELETE | `/api/customer/reviews/{id}/comments/{commentId}` | `ICustomerPortalRepository.DeleteComment` |
| POST | `/api/customer/reviews/{id}/respond` | `ICustomerPortalRepository.Respond` |
| GET | `/api/customer/support/services` | `ISupportTicketService.GetAvailableServicesAsync` |
| GET | `/api/customer/support/tickets` | `ISupportTicketService.GetAllForTenantAsync` |
| GET | `/api/customer/support/tickets/{id}` | `ISupportTicketService.GetByIdForCustomerAsync` |
| GET | `/api/customer/support/tickets/{id}/images/{imageId}` | `ISupportTicketService.GetByIdForCustomerAsync` |
| POST | `/api/customer/support/tickets` | `ISupportTicketService.CreateCustomerTicketAsync` |
| POST | `/api/customer/support/tickets/{id}/reopen` | `ISupportTicketService.ReopenByCustomerAsync` |
| GET | `/api/customer/notifications` | `ISupportTicketService.GetCustomerNotificationsAsync` |
| GET | `/api/customer/notifications/unread-count` | `ISupportTicketService.GetCustomerUnreadNotificationCountAsync` |
| PATCH | `/api/customer/notifications/{id}/read` | `ISupportTicketService.MarkCustomerNotificationReadAsync` |
| POST | `/api/customer/notifications/mark-all-read` | `ISupportTicketService.MarkAllCustomerNotificationsReadAsync` |
| GET | `/api/sms/esms/callback` | `SmsCallbackProcessor.Process` |

### InternalHost.Accounts.cs (14 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/auth/csrf` | ngay trong file |
| POST | `/api/internal/auth/login` | `IInternalRepository.Authenticate` |
| GET | `/api/internal/auth/me` | ngay trong file |
| POST | `/api/internal/auth/logout` | ngay trong file |
| POST | `/api/internal/auth/change-password` | `IEmployeeAdmin.ChangePassword`, `IInternalRepository.GetUser` |
| GET | `/api/internal/profile` | `EmployeeProfileService.GetAsync` |
| POST | `/api/internal/profile/email/code` | `EmployeeProfileService.SendEmailCodeAsync` |
| POST | `/api/internal/profile/email` | `EmployeeProfileService.ConfirmEmailAsync` |
| GET | `/api/internal/admin/employees` | `IEmployeeAdmin.Employees` |
| GET | `/api/internal/admin/departments` | `IEmployeeAdmin.Departments` |
| POST | `/api/internal/admin/employees` | `IEmployeeAdmin.Create` |
| PUT | `/api/internal/admin/employees/{id}/position` | `IEmployeeAdmin.SetPosition` |
| PUT | `/api/internal/admin/employees/{id}/status` | `IEmployeeAdmin.SetStatus` |
| POST | `/api/internal/admin/employees/{id}/reset-password` | `IEmployeeAdmin.ResetPassword` |

### InternalHost.Catalog.cs (25 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/crm/customers` | `ICatalogAdmin.Customers` |
| GET | `/api/internal/crm/owners` | ngay trong file |
| POST | `/api/internal/crm/customers` | `IInternalRepository.CreateCustomer`, `CustomerWelcomeMailer.TrySendAsync`, `ICatalogAdmin.CustomerRow` |
| POST | `/api/internal/crm/customers/{id}/businesses` | `IInternalRepository.CreateBusiness` |
| GET | `/api/internal/crm/customers/{id}/businesses` | `IInternalRepository.Businesses` |
| PUT | `/api/internal/crm/customers/{id}` | `ICatalogAdmin.UpdateCustomer` |
| PUT | `/api/internal/crm/customers/{id}/status` | `ICatalogAdmin.SetCustomerStatus` |
| PUT | `/api/internal/crm/customers/{id}/owner` | `ICatalogAdmin.SetCustomerOwner` |
| GET | `/api/internal/catalog/products` | `ICatalogAdmin.Products` |
| GET | `/api/internal/catalog/categories` | `ICatalogAdmin.Categories` |
| GET | `/api/internal/catalog/services` | `ICatalogAdmin.Services` |
| POST | `/api/internal/catalog/products` | `ICatalogAdmin.SaveProduct` |
| PUT | `/api/internal/catalog/products/{id}` | `ICatalogAdmin.SaveProduct` |
| GET | `/api/internal/org/departments` | `ICatalogAdmin.Departments` |
| PUT | `/api/internal/org/departments/{id}` | `ICatalogAdmin.UpdateDepartment` |
| GET | `/api/internal/customers/{id}/profile` | `InternalRepository.CustomerProfileFor` |
| GET | `/api/internal/customers/lookup` | `InternalRepository.LookupCustomers` |
| GET | `/api/internal/customers` | `IInternalRepository.Customers` |
| GET | `/api/internal/customers/{id}/businesses` | `IInternalRepository.Businesses` |
| POST | `/api/internal/customers/{id}/businesses` | `IInternalRepository.CreateBusiness` |
| POST | `/api/internal/customers` | `IInternalRepository.CreateCustomer`, `CustomerWelcomeMailer.TrySendAsync` |
| GET | `/api/internal/products` | `IInternalRepository.Products` |
| GET | `/api/internal/employees` | `IInternalRepository.Employees` |
| POST | `/api/internal/customers/{id}/reset-temp-password` | `IContractReviewRepository.ResetTemporaryPassword` |
| POST | `/api/internal/customers/{id}/account` | `IContractReviewRepository.CreateCustomerAccount` |

### InternalHost.Contracts.cs (27 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/contract-drafts/{id}/approval` | `InternalApprovalService.View` |
| POST | `/api/internal/contract-drafts/{id}/approval/{action}` | `InternalApprovalService.Act` |
| POST | `/api/internal/contract-drafts/{id}/internal-comments` | `InternalApprovalService.Comment` |
| GET | `/api/internal/contracts/expiring` | `ContractExpiryReminders.Expiring` |
| GET | `/api/internal/contract-notifications` | `ContractNotificationFeed.List` |
| POST | `/api/internal/contract-notifications/{id}/read` | `ContractNotificationFeed.MarkRead` |
| POST | `/api/internal/contract-notifications/read-all` | `ContractNotificationFeed.MarkRead` |
| DELETE | `/api/internal/contract-drafts/{id}` | `ContractHardDelete.Delete` |
| GET | `/api/internal/contract-progress` | `ContractProgressService.List` |
| GET | `/api/internal/contract-drafts/{id}/renewal-source` | `InternalDraftService.RenewalSource` |
| GET | `/api/internal/contract-drafts` | `IInternalRepository.Drafts` |
| GET | `/api/internal/contract-drafts/{id}` | `InternalDraftService.Get` |
| GET | `/api/internal/contract-drafts/{id}/related` | `InternalRepository.Related` |
| GET | `/api/internal/contract-drafts/{id}/dependent-templates` | `InternalRepository.DependentSource` |
| POST | `/api/internal/contract-drafts` | `InternalDraftService.Save` |
| PUT | `/api/internal/contract-drafts/{id}` | `InternalDraftService.Save` |
| POST | `/api/internal/contract-drafts/{id}/send-review` | `IContractReviewRepository.SendReview` |
| GET | `/api/internal/contract-drafts/{id}/reviews` | `IContractReviewRepository.Reviews` |
| GET | `/api/internal/contract-drafts/{id}/versions` | `IContractReviewRepository.VersionHistory` |
| GET | `/api/internal/contract-drafts/{id}/internal-approval` | `IContractReviewRepository.InternalApproval` |
| POST | `/api/internal/contract-drafts/{id}/internal-approval` | `IContractReviewRepository.ResolveInternalApproval`, `IInternalSigningService.StartAfterFinalApproval` |
| POST | `/api/internal/contract-drafts/{id}/versions` | `IContractReviewRepository.CreateVersion` |
| POST | `/api/internal/contract-reviews/{id}/followup` | `IContractReviewRepository.Followup` |
| POST | `/api/internal/contract-reviews/{id}/comments` | `IContractReviewRepository.EmployeeComment` |
| POST | `/api/internal/contract-comments/{id}/resolve` | `IContractReviewRepository.ResolveComment` |
| POST | `/api/internal/contract-reviews/{id}/resend-link` | `IContractReviewRepository.ResendLink` |
| POST | `/api/internal/contract-reviews/{id}/resend-otp` | `ReviewLinkOtp.ResendByEmployee`, `ICustomerPortalRepository.ActiveLink` |

### InternalHost.DraftWord.cs (16 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/contract-drafts/{id}/word/content` | `InternalDraftService.Get`, `InternalWordTemplates.Render` |
| POST | `/api/internal/contract-drafts/from-renewal/{id}/word/extract` | `InternalWordTemplates.ReadWord`, `InternalWordTemplates.Extract` |
| POST | `/api/internal/contract-drafts/from-template/{id}/word/extract` | `InternalWordTemplates.ReadWord`, `InternalWordTemplates.Extract` |
| POST | `/api/internal/contract-drafts/from-renewal/{id}/word/office-open` | `InternalWordTemplates.OfficeOpen` |
| POST | `/api/internal/contract-drafts/from-template/{id}/word/office-open` | `InternalWordTemplates.OfficeOpen` |
| POST | `/api/internal/contract-drafts/from-renewal/{id}/word/office-refill` | `InternalWordTemplates.OfficeRefill` |
| POST | `/api/internal/contract-drafts/from-template/{id}/word/office-refill` | `InternalWordTemplates.OfficeRefill` |
| POST | `/api/internal/contract-drafts/from-renewal/{id}/word/office-preview` | `InternalWordTemplates.OfficePreview` |
| POST | `/api/internal/contract-drafts/from-template/{id}/word/office-preview` | `InternalWordTemplates.OfficePreview` |
| POST | `/api/internal/contract-drafts/{id}/word/extract` | `InternalDraftService.Get`, `InternalWordTemplates.ReadWord`, `InternalWordTemplates.Extract` |
| POST | `/api/internal/contract-drafts/{id}/word/office-open` | `InternalWordTemplates.OfficeOpen` |
| POST | `/api/internal/contract-drafts/{id}/word/office-refill` | `InternalWordTemplates.OfficeRefill` |
| POST | `/api/internal/contract-drafts/{id}/word/office-preview` | `InternalWordTemplates.OfficePreview` |
| POST | `/api/internal/contract-drafts/{id}/word/preview` | `InternalWordTemplates.Preview` |
| POST | `/api/internal/contract-drafts/{id}/word/activate` | `InternalWordTemplates.SaveDraftWord` |
| POST | `/api/internal/contract-drafts/word-preview` | `InternalDraftService.Get`, `IInternalRepository.Templates`, `InternalWordTemplates.Render` |

### InternalHost.Quotations.cs (10 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/quotations/customers` | ngay trong file |
| GET | `/api/internal/quotations` | `QuotationDocumentService.List` |
| POST | `/api/internal/quotations` | `QuotationDocumentService.Create` |
| POST | `/api/internal/quotations/{id}/duplicate` | `QuotationDocumentService.Duplicate` |
| PUT | `/api/internal/quotations/{id}/customer` | `QuotationDocumentService.AssignCustomer` |
| DELETE | `/api/internal/quotations/{id}` | `ContractHardDelete.DeleteQuotationDraft` |
| GET | `/api/internal/quotations/{id}/file` | `QuotationDocumentService.Read` |
| PUT | `/api/internal/quotations/{id}/file` | `QuotationDocumentService.Save` |
| POST | `/api/internal/quotations/{id}/send` | `QuotationDocumentService.SendState`, `IContractReviewRepository.SendReview` |
| GET | `/api/internal/quotations/{id}/reviews` | `IContractReviewRepository.Reviews` |

### InternalHost.Signing.cs (13 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/signed-contracts` | `ICustomerSigningService.SignedContracts` |
| GET | `/api/internal/contract-after-signing` | `ContractAfterSigningService.List` |
| PUT | `/api/internal/signed-contracts/{documentId}/versions/{versionId}/handover` | `ContractAfterSigningService.RecordHandover` |
| GET | `/api/internal/signed-contracts/{documentId}/versions/{versionId}/payments` | `ICustomerSigningService.SignedPayments` |
| POST | `/api/internal/signed-contracts/{documentId}/versions/{versionId}/payments/{installmentId}/confirm` | `ICustomerSigningService.ConfirmSignedPayment` |
| GET | `/api/internal/signed-contracts/{documentId}/versions/{versionId}/pdf` | `ICustomerSigningService.InternalFinalDocument` |
| GET | `/api/internal/contract-signing-monitor` | `IInternalRepository.SigningMonitor` |
| GET | `/api/internal/contract-signing-monitor/{id}` | `IInternalRepository.SigningMonitorDetail` |
| POST | `/api/internal/contract-drafts/{id}/ensure-signing` | `IInternalSigningService.StartAfterFinalApproval` |
| GET | `/api/internal/company-signing/queue` | `IInternalSigningService.Queue` |
| GET | `/api/internal/contract-drafts/{id}/print-pdf` | `IInternalSigningService.PrintPdf` |
| GET | `/api/internal/company-signing/{id}/document` | `IInternalSigningService.CompanyDocument` |
| POST | `/api/internal/company-signing/{id}/sign` | `IInternalSigningService.SignCompany` |

### InternalHost.Templates.cs (29 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| DELETE | `/api/internal/contract-templates/{id}` | `InternalRepository.DeleteTemplate` |
| GET | `/api/internal/contract-template-library` | `InternalRepository.TemplateLibrary` |
| PUT | `/api/internal/contract-templates/{id}` | `InternalRepository.UpdateTemplate` |
| POST | `/api/internal/contract-templates/{id}/restore` | `InternalRepository.RestoreTemplate` |
| GET | `/api/internal/contract-templates/{id}/format` | `ContractFormatSettings.Get` |
| GET | `/api/internal/contract-templates/format-defaults` | ngay trong file |
| POST | `/api/internal/contract-templates/{id}/format-preview` | `IInternalRepository.Templates`, `InternalWordTemplates.PreviewStoredWord` |
| PUT | `/api/internal/contract-templates/{id}/format` | `ContractFormatSettings.Save` |
| GET | `/api/internal/document-categories` | `DocumentCategories.List` |
| POST | `/api/internal/document-categories` | `DocumentCategories.Create` |
| PUT | `/api/internal/document-categories/{id}` | `DocumentCategories.Update` |
| DELETE | `/api/internal/document-categories/{id}` | `DocumentCategories.Delete` |
| GET | `/api/internal/contract-templates` | `IInternalRepository.Templates` |
| GET | `/api/internal/template-library` | `InternalRepository.TemplateLibrary` |
| GET | `/api/internal/template-library/{id}/editor` | `InternalRepository.TemplateLibrary`, `InternalWordTemplates.OpenTemplate` |
| POST | `/api/internal/template-library/{id}/preview` | `InternalRepository.TemplateLibrary`, `InternalWordTemplates.Preview` |
| PUT | `/api/internal/template-library/{id}` | `InternalWordTemplates.Activate` |
| POST | `/api/internal/contract-templates/word/blank` | ngay trong file |
| POST | `/api/internal/contract-templates/word/extract` | `InternalWordTemplates.Extract` |
| POST | `/api/internal/contract-templates/word/preview` | `InternalWordTemplates.Preview` |
| POST | `/api/internal/contract-templates/word/activate` | `InternalWordTemplates.Activate` |
| GET | `/api/internal/contract-templates/{id}/word-details` | `IInternalRepository.Templates`, `InternalWordTemplates.ReadWord` |
| POST | `/api/internal/contract-templates/{id}/word-preview` | `IInternalRepository.Templates`, `InternalWordTemplates.PreviewStoredWord` |
| GET | `/api/internal/contract-templates/{id}` | `IInternalRepository.Templates` |
| GET | `/api/internal/number-rules/types` | `DocumentCategories.NumberCodes` |
| PUT | `/api/internal/number-rules/types/{id}` | `DocumentCategories.SetNumberCode` |
| GET | `/api/internal/number-rules/{owner}` | `ContractNumberRules.CheckOwner`, `ContractNumberRules.Read` |
| POST | `/api/internal/number-rules/{owner}` | `ContractNumberRules.Save` |
| PUT | `/api/internal/number-rules/{owner}` | `ContractNumberRules.Save` |

### InternalHost.Tickets.cs (17 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/tickets` | `ISupportTicketService.GetPageForAdminAsync`, `ISupportTicketService.GetAllForAdminAsync` |
| GET | `/api/internal/tickets/{id}` | `ISupportTicketService.GetByIdAsync` |
| GET | `/api/internal/tickets/{id}/images/{imageId}` | `ISupportTicketService.GetByIdAsync` |
| GET | `/api/internal/tickets/{id}/staff` | `ISupportTicketService.GetDepartmentStaffAsync` |
| POST | `/api/internal/tickets/{id}/assign` | `ISupportTicketService.AssignToStaffAsync` |
| GET | `/api/internal/tickets/{id}/transfer-targets` | `ISupportTicketService.GetTransferTargetsAsync` |
| POST | `/api/internal/tickets/{id}/transfer` | `ISupportTicketService.TransferToDepartmentAsync` |
| POST | `/api/internal/tickets/{id}/staff-complete` | `ISupportTicketService.StaffCompleteAsync` |
| POST | `/api/internal/tickets/{id}/resolve` | `ISupportTicketService.HeadResolveAsync` |
| PATCH | `/api/internal/tickets/{id}/status` | `ISupportTicketService.UpdateTicketStatusAsync` |
| GET | `/api/internal/tickets/notifications` | `ISupportTicketService.GetAdminNotificationsAsync` |
| PATCH | `/api/internal/tickets/notifications/{id}/read` | `ISupportTicketService.MarkAdminNotificationReadAsync` |
| POST | `/api/internal/tickets/notifications/mark-all-read` | `ISupportTicketService.MarkAllAdminNotificationsReadAsync` |
| GET | `/api/internal/director/tickets` | `ISupportTicketService.GetPageForDirectorAsync` |
| GET | `/api/internal/director/tickets/{id}/images/{imageId}` | `ISupportTicketService.GetByIdForDirectorAsync` |
| GET | `/api/internal/director/tickets/{id}` | `ISupportTicketService.GetByIdForDirectorAsync` |
| POST | `/api/internal/director/tickets/{id}/delete` | `ISupportTicketService.DeleteByDirectorAsync`, `ISupportTicketService.GetImageAsync` |

### InternalHost.cs (2 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/health/onlyoffice` | ngay trong file |
| GET | `/health/master` | ngay trong file |

### OnlyOfficeEndpoints.cs (5 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| GET | `/api/internal/onlyoffice/files/{key}` | ngay trong file |
| POST | `/api/internal/onlyoffice/callback/{key}` | ngay trong file |
| POST | `/api/internal/onlyoffice/session` | ngay trong file |
| POST | `/api/internal/onlyoffice/download` | ngay trong file |
| POST | `/api/customer/onlyoffice/session` | ngay trong file |

### ScanEndpoints.cs (45 API)

| Cách gọi | Địa chỉ | Hàm xử lý |
|---|---|---|
| POST | `/api/internal/network-scanner` | ngay trong file |
| GET | `/api/internal/scan-access` | ngay trong file |
| POST | `/api/internal/scans/searchable-pdf` | `IScanSearchablePdfMaker.MakeAsync` |
| GET | `/api/internal/contract-documents` | `SignedEvidenceService.PageContractsAsync` |
| GET | `/api/internal/contract-documents/{documentId}/signed-evidence` | `SignedEvidenceService.GetOverviewAsync` |
| POST | `/api/internal/contract-documents/{documentId}/paper-steps` | `SignedEvidenceService.SetPaperStepAsync` |
| POST | `/api/internal/contract-documents/{documentId}/paper-copies` | `SignedEvidenceService.SetPaperCopiesAsync` |
| POST | `/api/internal/contract-documents/{documentId}/signed-evidence` | `SignedEvidenceService.UploadAsync`, `SignedEvidenceService.GetOverviewAsync` |
| GET | `/api/internal/signed-evidence/browse` | `ScanSearchService.BrowseAsync` |
| GET | `/api/internal/signed-evidence/search` | `ScanSearchService.SearchAsync` |
| GET | `/api/internal/signed-evidence/{evidenceId}/file` | `SignedEvidenceService.GetFileAsync` |
| POST | `/api/internal/signed-evidence/{evidenceId}/email` | `ScanEmailService.SendEvidenceAsync` |
| GET | `/api/internal/scan-emails/{jobId}` | `ScanEmailService.Progress` |
| POST | `/api/internal/signed-evidence/{evidenceId}/accept` | `SignedEvidenceService.AcceptAsync`, `SignedEvidenceService.GetOverviewAsync`, `SignedEvidenceService.DocumentOfAsync` |
| POST | `/api/internal/signed-evidence/{evidenceId}/reject` | `SignedEvidenceService.RejectAsync`, `SignedEvidenceService.GetOverviewAsync`, `SignedEvidenceService.DocumentOfAsync` |
| POST | `/api/internal/signed-evidence/{evidenceId}/supersede` | `SignedEvidenceService.SupersedeAsync`, `SignedEvidenceService.GetOverviewAsync`, `SignedEvidenceService.DocumentOfAsync` |
| POST | `/api/internal/signed-evidence/{evidenceId}/keywords/retry` | `SignedEvidenceService.RetryKeywordsAsync` |
| POST | `/api/internal/signed-evidence/{evidenceId}/keywords` | `SignedEvidenceService.AddKeywordAsync` |
| DELETE | `/api/internal/signed-evidence/{evidenceId}/keywords/{keywordId}` | `SignedEvidenceService.RemoveKeywordAsync` |
| POST | `/api/internal/scanned-contracts/batches` | `ScannedContractService.GetBatchAsync`, `ScannedContractService.UploadBatchAsync` |
| GET | `/api/internal/scanned-contracts/batches` | `ScannedContractService.ListBatchesAsync` |
| GET | `/api/internal/scanned-contracts/jobs/{jobId}` | `ScannedContractService.GetJobAsync` |
| GET | `/api/internal/scanned-contracts/jobs/{jobId}/file` | `ScannedContractService.GetJobFileAsync` |
| POST | `/api/internal/scanned-contracts/jobs/{jobId}/retry` | `ScannedContractService.GetJobAsync`, `ScannedContractService.RetryAsync` |
| POST | `/api/internal/scanned-contracts/jobs/{jobId}/email` | `ScanEmailService.SendScannedJobAsync` |
| POST | `/api/internal/scanned-contracts/jobs/{jobId}/keywords` | `ScannedContractService.AddKeywordAsync` |
| DELETE | `/api/internal/scanned-contracts/jobs/{jobId}/keywords/{keywordId}` | `ScannedContractService.RemoveKeywordAsync` |
| DELETE | `/api/internal/scanned-contracts/jobs/{jobId}` | `ScannedContractService.DeleteJobAsync` |
| GET | `/api/internal/scanned-contracts/labels` | `ScannedContractService.ListLabelsAsync` |
| POST | `/api/internal/scanned-contracts/labels` | `ScannedContractService.CreateLabelAsync` |
| PUT | `/api/internal/scanned-contracts/labels/{labelId}` | `ScannedContractService.UpdateLabelAsync` |
| DELETE | `/api/internal/scanned-contracts/labels/{labelId}` | `ScannedContractService.DeleteLabelAsync` |
| PUT | `/api/internal/scanned-contracts/jobs/{jobId}/labels` | `ScannedContractService.SetJobLabelsAsync` |
| POST | `/api/internal/scanned-contracts/jobs/{jobId}/confirm` | `ScannedContractService.ConfirmAsync`, `ScannedContractService.GetJobAsync` |
| GET | `/api/internal/scanned-contracts` | `ScannedContractService.ListContractsAsync` |
| GET | `/api/internal/scanned-contracts/{contractId}/file` | `ScannedContractService.GetContractFileAsync` |
| GET | `/api/internal/scanned-contracts/customers` | `ScannedContractService.FindCustomersAsync` |
| GET | `/api/internal/scanned-contracts/contract-types` | `ScannedContractService.ListContractTypesAsync` |
| GET | `/api/internal/encryption-keys` | `FileProtectionService.ListKeysAsync` |
| POST | `/api/internal/encryption-keys/{employeeId}/revoke` | `FileProtectionService.RevokeKeyAsync` |
| POST | `/api/internal/encryption-keys/{employeeId}/recover-files` | `FileProtectionService.RecoverFilesAsync` |
| GET | `/api/internal/encryption-keys/me` | `FileKeyOwnerService.MineAsync` |
| POST | `/api/internal/encryption-keys/me/code` | `FileKeyOwnerService.SendCodeAsync` |
| POST | `/api/internal/encryption-keys/me` | `FileKeyOwnerService.SetAsync` |
| POST | `/api/internal/encryption-keys/me/change` | `FileKeyOwnerService.ChangeAsync` |

<!-- hết phần tự sinh -->
