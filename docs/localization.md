# Interface language: English / 中文 / Bahasa Melayu

HQ HRMS shows its interface in English (`en`), Simplified Chinese (`zh-CN`) or Malay (`ms`).
Users switch with the **EN | 中文 | BM** control (profile menu, login page, careers and candidate pages).

## How it works

| Piece | Where |
|---|---|
| Supported languages, cookie name | `Services/Localization/AppCultures.cs` |
| Translation files (one per module) | `Resources/i18n/{zh-CN,ms}/<module>.json`, browser strings in `Resources/i18n/{zh-CN,ms}/js/<module>.json` |
| Catalog + `IStringLocalizer` | `Services/Localization/TranslationCatalog.cs`, `JsonStringLocalizer.cs` |
| Static helper for C# | `Services/Localization/Loc.cs` |
| Choosing the language per request | `Services/Localization/RequestLanguageMiddleware.cs` (cookie `HRMS.Lang` → browser `Accept-Language` → English) |
| Browser dictionary + `window.t()` | `GET /i18n/{culture}.js`, included by `Pages/Shared/_I18nHead.cshtml` in every layout |
| Switcher | `Pages/Shared/_LanguageSwitcher.cshtml`, posts to `Pages/Language.cshtml.cs` |
| Saved per user | `dbo.user_preferences` (`Database/189_UserLanguagePreference.sql`), applied at sign-in |

**The English text is the key.** There is no English file: anything without a translation simply shows in English,
so a missing translation never breaks a page.

Only `CultureInfo.CurrentUICulture` changes with the language. `CurrentCulture` (number/currency/date formatting and
form-value parsing) is left as it was, so payroll amounts, date inputs and model binding behave exactly as before.

## Marking text for translation

### Razor (`.cshtml`)

`L` is injected into every view by `Pages/_ViewImports.cshtml`.

```cshtml
<h1>@L["Leave records"]</h1>
<input placeholder="@L["Search employees"]" />
<p>@L["Showing {0} of {1} employees", Model.Shown, Model.Total]</p>
<option value="Approved">@L["Approved"]</option>      @* translate the text, never the value *@
@{ var label = Model.IsActive ? L["Active"] : L["Inactive"]; }   @* LocalizedString; use .Value where a string is required *@
```

* Inside `<script>` blocks in a `.cshtml` file use `@Json.Serialize(L["Saved"].Value)` (HTML encoding would corrupt a JS string).
* Fixed sets of values that come from code or the database (status names, module names, reference values) can be shown
  with `@L[item.Status]` — but the checker cannot see dynamic keys, so add every possible value to the JSON yourself.
* Prefer whole sentences as keys. Split a sentence only where markup (a link, `<strong>`) forces it.
* Never use `Html.Raw` on a translation.

### C# (page models, services, PDFs)

```csharp
using HrmsLogin.Services.Localization;
StatusMessage = Loc.T("Leave application submitted.");
return BadRequest(new { message = Loc.T("{0} is not a working day.", date.ToString("d MMM yyyy")) });
var subject = Loc.For(recipientCulture, "Your leave was approved");     // someone else's language
```

`[Required(ErrorMessage = "…")]`, other validation `ErrorMessage = "…"` and `[Display(Name = "…")]` are translated
automatically — just add their text to the JSON.

**Do not translate** text that is stored in the database (audit trail entries, notification records, history),
logged, compared in code, used as a key/code/slug/CSS class/`data-*` value read by scripts, sent to external systems,
or posted back as a form value. Never translate user-entered data, people's names or company names.

### JavaScript (`wwwroot/js`)

`window.t` is defined before any page script runs:

```js
showToast(t('Changes saved.'));
label.textContent = t('{0} selected', count);
```

Keys used with `t()` must be in a `js/` file (`Resources/i18n/{zh-CN,ms}/js/<module>.json`) — only those are sent to
the browser. A string can be in both a normal and a `js/` file if both server and browser use it.

## Checking

```bash
python3 scripts/i18n-missing.py Pages/Leave wwwroot/js/leave.js     # lists untranslated keys as a JSON skeleton
dotnet test tests/HRMS.Tests/HRMS.Tests.csproj --filter "FullyQualifiedName~TranslationCatalogTests"
```

The tests fail when a marked string has no Chinese or Malay translation, when the two catalogs hold different keys,
or when a `{0}` placeholder is lost in translation.

## Glossary (use consistently)

| English | 中文 (Simplified) | Bahasa Melayu |
|---|---|---|
| Dashboard | 仪表板 | Papan pemuka |
| Employee | 员工 | Pekerja |
| Leave | 休假 / 假期 | Cuti |
| Annual leave | 年假 | Cuti tahunan |
| Medical leave / Sick leave | 病假 | Cuti sakit |
| Payroll | 薪资 | Gaji / Penggajian |
| Payslip | 工资单 | Slip gaji |
| Claim | 报销 | Tuntutan |
| Overtime | 加班 | Kerja lebih masa |
| Allowance | 津贴 | Elaun |
| Deduction | 扣除项 | Potongan |
| Bonus | 奖金 | Bonus |
| EPF | 公积金 (EPF) | KWSP |
| SOCSO | 社险 (SOCSO) | PERKESO |
| EIS | 就业保险 (EIS) | SIP |
| PCB / MTD | 每月预扣税 (PCB) | PCB / PCB (Potongan Cukai Bulanan) |
| Income tax | 所得税 | Cukai pendapatan |
| Tabung Haji | 朝圣基金 (Tabung Haji) | Tabung Haji |
| Approve / Approval | 批准 / 审批 | Lulus / Kelulusan |
| Reject | 拒绝 | Tolak |
| Pending | 待处理 | Belum selesai |
| Submit | 提交 | Hantar |
| Save | 保存 | Simpan |
| Cancel | 取消 | Batal |
| Delete | 删除 | Padam |
| Edit | 编辑 | Sunting |
| Search | 搜索 | Cari |
| Department | 部门 | Jabatan |
| Position | 职位 | Jawatan |
| Job grade | 职级 | Gred jawatan |
| Branch / Site | 分行 / 地点 | Cawangan / Lokasi |
| Company | 公司 | Syarikat |
| Recruitment | 招聘 | Pengambilan |
| Requisition | 招聘申请 | Permohonan pengambilan |
| Vacancy | 职位空缺 | Kekosongan jawatan |
| Candidate | 候选人 | Calon |
| Interview | 面试 | Temu duga |
| Offer (job offer) | 录用通知 | Tawaran kerja |
| Appraisal | 绩效考核 | Penilaian prestasi |
| KPI | 关键绩效指标 (KPI) | KPI |
| Scorecard | 计分卡 | Kad skor |
| Feedback | 反馈 | Maklum balas |
| Asset | 资产 | Aset |
| Training / Course | 培训 / 课程 | Latihan / Kursus |
| Audit trail | 审计记录 | Jejak audit |
| Role | 角色 | Peranan |
| User group | 用户组 | Kumpulan pengguna |
| Access right | 访问权限 | Hak akses |
| Module | 模块 | Modul |
| Setup | 设置 | Tetapan |
| Invoice | 发票 | Invois |
| Purchase order | 采购订单 | Pesanan belian |
| Quotation | 报价单 | Sebut harga |
| Holiday | 公共假期 | Cuti umum |
| Shift | 班次 | Syif |

Chinese uses Simplified characters as used in Malaysia. Malay follows Malaysian Bahasa Melayu (not Indonesian).
Translations were drafted with AI assistance and should be reviewed by native speakers.

## Main_New_UI integration — 18 November 2026

Koo-Language is merged into Main_New_UI while retaining the new My Space/My Team hierarchy, employee reporting-line rules, required emergency contacts, written bank input and relocated System Setup pages. New navigation labels, payroll/accounting menu titles and recently added employee validation/help text have Chinese and Malay entries in navigation-merge.json. Module Setup and the permission matrix translate display labels while leaving editable stored names, codes and permission identifiers unchanged.

The account menu language form posts normally to /Language and returns to the current local URL. No authentication cookie is cleared and no sign-out action is invoked. Sign-out confirmation binds only to form[data-signout-form] on the actual /Logout form, not the first form in the account menu. This fixes the language form being mistaken for sign-out.

Deployment: use the merged code and restart the app to load the catalogues. Existing language migrations 189_UserLanguagePreference.sql and 194_EmailTemplateLanguages.sql are separate from 190_RelocateOnboardingUserGroupsAndEmailDeliveryToSystemSetup.sql (the e-mail template script was renumbered from 190 to 194 to avoid the clash; it is idempotent, so a database that already ran it under the old name is unaffected). Do not run a broad development seed against an established database. No database or permission migration is needed for the sign-out form fix or the extra UI translations.

Checks: scripts/i18n-missing.py verifies marked strings across pages/services/models/browser scripts; TranslationCatalogTests verify key parity, values and placeholders; LanguageSwitchTests check language cookies and invalid inputs; tests/ui/language-signout.logic.cjs checks that language submission cannot open the sign-out dialog. User/company names, entered content, codes, dates and statutory abbreviations are intentionally preserved. This check does not certify human translation quality or every runtime data-driven label.
