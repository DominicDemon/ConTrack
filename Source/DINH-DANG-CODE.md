# Định dạng code

Cả nhóm dùng chung một bộ quy tắc, để code của mọi người trông như nhau và khi gộp nhánh không bị xung đột chỉ vì khoảng trắng hay xuống dòng.

## Chạy trước khi commit

Trong thư mục `Source`:

```powershell
.\scripts\format.ps1          # định dạng toàn bộ
.\scripts\format.ps1 -Check   # chỉ kiểm tra, không sửa file
```

`-Check` kiểm tra luôn cả [bản đồ code](BAN-DO-CODE.md) còn khớp với code hay không.

Lần đầu cần chạy `npm install` trong `SystemAdmin` để có Prettier. CSharpier được script tự cài.

| Phần | Công cụ | Độ rộng dòng |
|---|---|---|
| Backend (`.cs`) | CSharpier | 140 |
| Hai web và `Shared` (`.ts`, `.tsx`, `.css`) | Prettier | 120 |
| App (`.dart`) | `dart format` | 80 |

Quy tắc nằm trong `.editorconfig`. Muốn đổi thì cả nhóm thống nhất rồi sửa ở đó, sau đó chạy lại toàn bộ.

## Gộp nhánh cũ (chưa định dạng) với nhánh Nhat

Nhánh nào tách ra trước đợt định dạng này mà đã có code mới thì làm theo thứ tự sau để đỡ xung đột:

1. Commit hết code đang làm.
2. Lấy quy tắc định dạng về nhánh của mình: `git checkout origin/Nhat -- .editorconfig .prettierrc.json .prettierignore .csharpierignore dotnet-tools.json scripts/format.ps1 SystemAdmin/package.json SystemAdmin/package-lock.json`
3. Chạy `npm install` trong `SystemAdmin`, rồi `.\scripts\format.ps1`, và commit.
4. Gộp: `git merge origin/Nhat`. Chỗ nào còn xung đột là chỗ hai bên cùng sửa thật.

Nhánh chưa có code mới thì chỉ cần pull nhánh Nhat.

## Xem ai viết dòng code (git blame)

Commit định dạng được ghi trong `.git-blame-ignore-revs` nên GitHub tự bỏ qua. Trên máy, chạy một lần:

```powershell
git config blame.ignoreRevsFile .git-blame-ignore-revs
```
