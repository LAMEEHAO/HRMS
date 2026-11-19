/* HQ HRMS - E-mail templates in the recipient's language (English / Chinese / Malay).
   E-mails are rendered in the recipient's saved interface language (dbo.user_preferences, 189).

   1. dbo.system_email_template_defaults holds the built-in Chinese (zh-CN) and Malay (ms) wording of
      every built-in template (EmailTemplateCatalog). English stays in code and remains the default.
      Every {{Placeholder}} token of the English wording is kept; the app validates each row again
      and ignores any row that breaks the template rules.
   2. Admin-edited language versions need no schema change: they are stored in the existing
      dbo.system_email_templates / dbo.system_email_template_versions tables under the code
      "<CODE>:<culture>" (for example PASSWORD_RESET:zh-CN), with their own drafts, publishing and
      immutable history. Existing rows are untouched and remain the English/default version.

   Resolution order for a recipient language: company version -> global version -> built-in
   translation (this table) -> the English chain exactly as before.
   Safe to run repeatedly: built-in rows are inserted or refreshed; nothing else is changed. */
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'dbo.system_email_template_defaults', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.system_email_template_defaults
    (
        code       nvarchar(80)      NOT NULL,
        culture    varchar(10)       NOT NULL,
        subject    nvarchar(250)     NOT NULL,
        body       nvarchar(max)     NOT NULL,
        updated_at datetimeoffset(7) NOT NULL CONSTRAINT DF_system_email_template_defaults_updated_at DEFAULT (SYSDATETIMEOFFSET()),
        CONSTRAINT PK_system_email_template_defaults PRIMARY KEY (code, culture),
        CONSTRAINT CK_system_email_template_defaults_culture CHECK (culture IN ('zh-CN', 'ms')),
        CONSTRAINT CK_system_email_template_defaults_content CHECK (LEN(subject) > 0 AND LEN(body) > 0 AND DATALENGTH(body) <= 40000)
    );
END
GO
DECLARE @n nchar(1) = NCHAR(10);
BEGIN TRY
    BEGIN TRANSACTION;
    MERGE dbo.system_email_template_defaults WITH (HOLDLOCK) AS target
    USING (VALUES
        (N'PASSWORD_RESET', 'zh-CN', N'重置您的 HRMS 密码',
         N'请使用此专属链接重置您的 HRMS 密码（60 分钟内有效）：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'如果您没有提出此请求，请忽略此邮件。'),
        (N'PASSWORD_RESET', 'ms', N'Tetapkan semula kata laluan HRMS anda',
         N'Gunakan pautan peribadi ini untuk menetapkan semula kata laluan HRMS anda (sah selama 60 minit):' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Jika anda tidak membuat permintaan ini, abaikan mesej ini.'),
        (N'PASSWORD_SETUP', 'zh-CN', N'设置您的 HRMS 密码',
         N'您的 HRMS 账户已创建。' + @n + N'您的登录电子邮件为 {{LoginEmail}}。' + @n + N'' + @n + N'请使用此专属链接设置密码（48 小时内有效）：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'如果您并未预期收到此邮件，可以忽略它。'),
        (N'PASSWORD_SETUP', 'ms', N'Tetapkan kata laluan HRMS anda',
         N'Akaun HRMS anda telah diwujudkan.' + @n + N'E-mel log masuk anda ialah {{LoginEmail}}.' + @n + N'' + @n + N'Tetapkan kata laluan anda menggunakan pautan peribadi ini (sah selama 48 jam):' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Jika anda tidak menjangkakan mesej ini, anda boleh mengabaikannya.'),
        (N'APPLICATION', 'zh-CN', N'完成您的求职申请',
         N'{{CandidateName}}，您好：' + @n + N'' + @n + N'请使用您的专属链接填写您的资料：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'此链接将在 {{ExpiryDays}} 天后失效。请勿转发。如果您并未预期收到此邮件，请联系人力资源部。'),
        (N'APPLICATION', 'ms', N'Lengkapkan permohonan kerja anda',
         N'Salam sejahtera {{CandidateName}},' + @n + N'' + @n + N'Sila gunakan pautan peribadi anda untuk melengkapkan butiran anda:' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Pautan ini akan tamat tempoh dalam {{ExpiryDays}} hari. Jangan kongsikannya. Hubungi Sumber Manusia jika anda tidak menjangkakan mesej ini.'),
        (N'FILLUP', 'zh-CN', N'填写您的面试前问卷',
         N'{{CandidateName}}，您好：' + @n + N'' + @n + N'请使用您的专属链接填写或更正您的面试前问卷（您的申请资料已存档）：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'此链接将在 {{ExpiryDays}} 天后失效。请勿转发。如果您并未预期收到此邮件，请联系人力资源部。'),
        (N'FILLUP', 'ms', N'Lengkapkan soal selidik pra-temu duga anda',
         N'Salam sejahtera {{CandidateName}},' + @n + N'' + @n + N'Sila gunakan pautan peribadi anda untuk melengkapkan atau membetulkan soal selidik pra-temu duga anda (butiran permohonan anda sudah ada dalam rekod):' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Pautan ini akan tamat tempoh dalam {{ExpiryDays}} hari. Jangan kongsikannya. Hubungi Sumber Manusia jika anda tidak menjangkakan mesej ini.'),
        (N'PREHIRE', 'zh-CN', N'填写您的入职前资料',
         N'{{CandidateName}}，您好：' + @n + N'' + @n + N'请使用您的专属链接填写您的入职前资料：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'此链接将在 {{ExpiryDays}} 天后失效。请勿转发。如果您并未预期收到此邮件，请联系人力资源部。'),
        (N'PREHIRE', 'ms', N'Lengkapkan butiran pra-pekerjaan anda',
         N'Salam sejahtera {{CandidateName}},' + @n + N'' + @n + N'Sila gunakan pautan peribadi anda untuk melengkapkan butiran pra-pekerjaan anda:' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Pautan ini akan tamat tempoh dalam {{ExpiryDays}} hari. Jangan kongsikannya. Hubungi Sumber Manusia jika anda tidak menjangkakan mesej ini.'),
        (N'OFFER_INVITATION', 'zh-CN', N'录用通知 · {{CompanyName}} {{PositionTitle}}',
         N'{{CandidateName}}，您好：' + @n + N'' + @n + N'我们很高兴向您发出 {{CompanyName}} {{PositionTitle}} 职位的录用通知。' + @n + N'' + @n + N'请使用您的专属链接查看并回复此录用通知：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'此链接将于 {{LinkExpiryDate}} 失效。请勿转发。如果您并未预期收到此邮件，请联系人力资源部。'),
        (N'OFFER_INVITATION', 'ms', N'Tawaran Kerja · {{PositionTitle}} di {{CompanyName}}',
         N'Salam sejahtera {{CandidateName}},' + @n + N'' + @n + N'Kami dengan sukacitanya menawarkan pekerjaan kepada anda bagi jawatan {{PositionTitle}} di {{CompanyName}}.' + @n + N'' + @n + N'Sila gunakan pautan peribadi anda untuk menyemak dan memberi maklum balas terhadap tawaran anda:' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Pautan ini akan tamat tempoh pada {{LinkExpiryDate}}. Jangan kongsikannya. Hubungi Sumber Manusia jika anda tidak menjangkakan mesej ini.'),
        (N'OFFER_LETTER', 'zh-CN', N'录用通知 · {{CompanyName}} {{PositionTitle}}（{{OfferNo}}）',
         N'尊敬的 {{CandidateName}}：' + @n + N'' + @n + N'我们很高兴向您发出 {{CompanyName}} {{PositionTitle}} 职位的录用通知（参考编号：{{OfferNo}}）。' + @n + N'' + @n + N'**录用要点**' + @n + N'- 职位：{{PositionTitle}}' + @n + N'- 聘用公司：{{CompanyName}}' + @n + N'- 基本薪金：{{Salary}}' + @n + N'- 试用期：{{Probation}}' + @n + N'- 拟定入职日期：{{StartDate}}' + @n + N'- 录用通知截止日期：{{ExpiryDate}}' + @n + N'' + @n + N'请通过您的安全链接查看完整的录用信，并确认接受或拒绝：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'接受录用后，系统将提示您填写入职前资料表。' + @n + N'' + @n + N'此专属链接将于 {{LinkExpiryDate}} 失效。请勿转发。' + @n + N'' + @n + N'此致' + @n + N'人力资源与招聘团队' + @n + N'{{CompanyName}}'),
        (N'OFFER_LETTER', 'ms', N'Tawaran Kerja · {{PositionTitle}} di {{CompanyName}} ({{OfferNo}})',
         N'{{CandidateName}} yang dihormati,' + @n + N'' + @n + N'Kami dengan sukacitanya menawarkan pekerjaan kepada anda bagi jawatan {{PositionTitle}} di {{CompanyName}} (Rujukan: {{OfferNo}}).' + @n + N'' + @n + N'**Ringkasan Utama Tawaran**' + @n + N'- Jawatan: {{PositionTitle}}' + @n + N'- Syarikat Majikan: {{CompanyName}}' + @n + N'- Gaji Pokok: {{Salary}}' + @n + N'- Tempoh Percubaan: {{Probation}}' + @n + N'- Tarikh Mula Dicadangkan: {{StartDate}}' + @n + N'- Tarikh Tamat Tawaran: {{ExpiryDate}}' + @n + N'' + @n + N'Sila semak surat tawaran penuh anda dan rekodkan penerimaan atau penolakan anda menggunakan pautan selamat anda:' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Setelah menerima tawaran, anda akan diminta melengkapkan borang pra-pekerjaan anda.' + @n + N'' + @n + N'Pautan peribadi ini akan tamat tempoh pada {{LinkExpiryDate}}. Sila jangan kongsikannya.' + @n + N'' + @n + N'Sekian, terima kasih.' + @n + N'Pasukan Sumber Manusia & Pengambilan' + @n + N'{{CompanyName}}'),
        (N'OFFER_ACCEPTED_CONFIRMATION', 'zh-CN', N'已确认接受录用 · {{CompanyName}} {{PositionTitle}}（{{OfferNo}}）',
         N'尊敬的 {{CandidateName}}：' + @n + N'' + @n + N'感谢您接受 {{CompanyName}} {{PositionTitle}} 职位的录用（录用参考编号：{{OfferNo}}）。您的接受已正式记录。' + @n + N'' + @n + N'**录用摘要**' + @n + N'- 职位：{{PositionTitle}}' + @n + N'- 聘用公司：{{CompanyName}}' + @n + N'- 录用参考编号：{{OfferNo}}' + @n + N'- 拟定入职日期：{{StartDate}}' + @n + N'' + @n + N'**人力资源团队的后续步骤**' + @n + N'- **1. 审核与核实：**我们的人力资源团队将审核您已接受的录用通知，以及您提交的个人、法定、银行、紧急联系人和其他证明资料；如有任何资料需要补充或更新，我们会与您联系。' + @n + N'- **2. 员工档案与账户设置：**核实完成后，人力资源部将建立您的员工档案、开设您的公司电子邮件账户，并将公司电子邮件的登录步骤发送至您的个人电子邮箱（随后会将 HRMS 门户密码设置链接发送至您的新公司电子邮箱）。' + @n + N'- **3. 入职与首日准备：**在您的拟定入职日期（{{StartDate}}）之前，人力资源部将安排您的入职事宜，并告知您首日报到的详情。' + @n + N'' + @n + N'如在入职前有任何疑问，请联系我们的人力资源与招聘团队。' + @n + N'' + @n + N'此致' + @n + N'人力资源与招聘团队' + @n + N'{{CompanyName}}'),
        (N'OFFER_ACCEPTED_CONFIRMATION', 'ms', N'Penerimaan Tawaran Disahkan · {{PositionTitle}} di {{CompanyName}} ({{OfferNo}})',
         N'{{CandidateName}} yang dihormati,' + @n + N'' + @n + N'Terima kasih kerana menerima tawaran pekerjaan kami bagi jawatan {{PositionTitle}} di {{CompanyName}} (Rujukan Tawaran: {{OfferNo}}). Penerimaan anda telah direkodkan secara rasmi.' + @n + N'' + @n + N'**Ringkasan Tawaran**' + @n + N'- Jawatan: {{PositionTitle}}' + @n + N'- Syarikat Majikan: {{CompanyName}}' + @n + N'- Rujukan Tawaran: {{OfferNo}}' + @n + N'- Tarikh Mula Dicadangkan: {{StartDate}}' + @n + N'' + @n + N'**Langkah Seterusnya oleh Pasukan Sumber Manusia**' + @n + N'- **1. Semakan & Pengesahan:** Pasukan Sumber Manusia kami akan menyemak tawaran yang anda terima bersama butiran peribadi, berkanun, bank, kenalan kecemasan dan dokumen sokongan yang anda hantar, dan akan menghubungi anda sekiranya terdapat maklumat yang perlu dilengkapkan atau dikemas kini.' + @n + N'- **2. Profil Pekerja & Persediaan Akaun:** Setelah pengesahan selesai, Sumber Manusia akan mewujudkan profil pekerja anda, menyediakan akaun e-mel rasmi syarikat anda, dan menghantar langkah log masuk e-mel syarikat ke e-mel peribadi anda (diikuti dengan pautan penetapan kata laluan portal HRMS yang dihantar ke e-mel syarikat baharu anda).' + @n + N'- **3. Persediaan Kemasukan & Hari Pertama:** Sebelum tarikh mula yang dicadangkan ({{StartDate}}), Sumber Manusia akan menyediakan urusan kemasukan anda dan memaklumkan butiran lapor diri Hari Pertama anda.' + @n + N'' + @n + N'Jika anda mempunyai sebarang pertanyaan sebelum tarikh mula anda, sila hubungi Pasukan Sumber Manusia & Pengambilan kami.' + @n + N'' + @n + N'Sekian, terima kasih.' + @n + N'Pasukan Sumber Manusia & Pengambilan' + @n + N'{{CompanyName}}'),
        (N'FILLUP_RECEIVED', 'zh-CN', N'感谢您填写资料',
         N'尊敬的 {{CandidateName}}：' + @n + N'' + @n + N'感谢您为 {{CompanyName}} 的申请 {{ApplicationNo}} 填写并提交员工资料表。' + @n + N'' + @n + N'我们的招聘团队已收到您的资料，并将与您联系告知后续步骤。' + @n + N'' + @n + N'此致' + @n + N'招聘团队' + @n + N'{{CompanyName}}'),
        (N'FILLUP_RECEIVED', 'ms', N'Terima kasih kerana melengkapkan maklumat anda',
         N'{{CandidateName}} yang dihormati,' + @n + N'' + @n + N'Terima kasih kerana melengkapkan dan menghantar borang maklumat pekerja anda bagi permohonan {{ApplicationNo}} dengan {{CompanyName}}.' + @n + N'' + @n + N'Pasukan pengambilan kami telah menerima maklumat anda dan akan menghubungi anda mengenai langkah seterusnya.' + @n + N'' + @n + N'Sekian, terima kasih.' + @n + N'Pasukan Pengambilan' + @n + N'{{CompanyName}}'),
        (N'APPLICATION_RECEIVED', 'zh-CN', N'已收到申请',
         N'谢谢！我们已收到您的申请。招聘团队将与您联系告知后续步骤。'),
        (N'APPLICATION_RECEIVED', 'ms', N'Permohonan diterima',
         N'Terima kasih. Permohonan anda telah diterima. Pasukan pengambilan akan menghubungi anda mengenai langkah seterusnya.'),
        (N'APPLICATION_REJECTED', 'zh-CN', N'您的求职申请最新进展',
         N'感谢您对本职位的关注以及为申请所付出的时间。经过慎重考虑，我们决定不再推进您对此职位的申请。祝您求职顺利。'),
        (N'APPLICATION_REJECTED', 'ms', N'Makluman mengenai permohonan kerja anda',
         N'Terima kasih atas minat anda dan masa yang telah anda luangkan untuk permohonan ini. Selepas pertimbangan yang teliti, kami tidak akan meneruskan permohonan anda bagi jawatan ini. Kami mendoakan kejayaan anda dalam pencarian kerja.'),
        (N'REJECTION', 'zh-CN', N'您的申请最新进展',
         N'感谢您的关注与付出的时间。我们将不再推进您对此职位空缺的申请。如有疑问，请联系招聘团队。'),
        (N'REJECTION', 'ms', N'Makluman permohonan anda',
         N'Terima kasih atas minat dan masa anda. Kami tidak akan meneruskan permohonan anda bagi kekosongan jawatan ini. Sila hubungi pasukan pengambilan jika anda mempunyai sebarang pertanyaan.'),
        (N'OFFER_APPROVAL_REQUIRED', 'zh-CN', N'录用通知待审批 · {{OfferNo}}（{{CandidateName}}）',
         N'您好：' + @n + N'' + @n + N'{{CandidateName}} 的录用通知 {{OfferNo}}（{{CompanyName}} {{PositionTitle}}）需要您在第 {{StepOrder}} 步（{{StepName}}）进行审批。' + @n + N'' + @n + N'拟定入职日期：{{StartDate}}' + @n + N'录用通知截止日期：{{ExpiryDate}}' + @n + N'' + @n + N'请登录 HRMS 招聘管理（录用通知）查看完整的聘用条款并记录您的决定。'),
        (N'OFFER_APPROVAL_REQUIRED', 'ms', N'Kelulusan Tawaran Kerja Diperlukan · {{OfferNo}} ({{CandidateName}})',
         N'Salam sejahtera,' + @n + N'' + @n + N'Tawaran kerja {{OfferNo}} untuk {{CandidateName}} ({{PositionTitle}} di {{CompanyName}}) memerlukan kelulusan anda di Langkah {{StepOrder}} ({{StepName}}).' + @n + N'' + @n + N'Tarikh Mula Dicadangkan: {{StartDate}}' + @n + N'Tarikh Tamat Tawaran: {{ExpiryDate}}' + @n + N'' + @n + N'Sila log masuk ke Pengurusan Pengambilan HRMS (Tawaran Kerja) untuk menyemak terma pekerjaan penuh dan merekodkan keputusan anda.'),
        (N'APPROVAL_REQUIRED', 'zh-CN', N'待审批 · {{ProcessName}} · {{ApplicantName}}',
         N'您好：' + @n + N'' + @n + N'{{ApplicantName}} 提交了一项{{ProcessName}}申请，需要您在第 {{LevelOrder}} 级（{{LevelName}}）审批。' + @n + N'' + @n + N'{{Summary}}' + @n + N'' + @n + N'请在此查看并作出决定：' + @n + N'{{ActionLink}}'),
        (N'APPROVAL_REQUIRED', 'ms', N'Kelulusan diperlukan · {{ProcessName}} · {{ApplicantName}}',
         N'Salam sejahtera,' + @n + N'' + @n + N'{{ApplicantName}} telah menghantar permohonan {{ProcessName}} yang memerlukan kelulusan anda di peringkat {{LevelOrder}} ({{LevelName}}).' + @n + N'' + @n + N'{{Summary}}' + @n + N'' + @n + N'Semak dan buat keputusan di sini:' + @n + N'{{ActionLink}}'),
        (N'APPROVAL_DECIDED', 'zh-CN', N'{{ProcessName}}申请{{Decision}}',
         N'{{ApplicantName}}，您好：' + @n + N'' + @n + N'您的{{ProcessName}}申请{{Decision}}。' + @n + N'' + @n + N'{{Summary}}' + @n + N'' + @n + N'审批人备注：{{Comment}}' + @n + N'' + @n + N'您可以在 HRMS 中查看：' + @n + N'{{ActionLink}}'),
        (N'APPROVAL_DECIDED', 'ms', N'Permohonan {{ProcessName}} {{Decision}}',
         N'Salam sejahtera {{ApplicantName}},' + @n + N'' + @n + N'Permohonan {{ProcessName}} anda telah {{Decision}}.' + @n + N'' + @n + N'{{Summary}}' + @n + N'' + @n + N'Ulasan pelulus: {{Comment}}' + @n + N'' + @n + N'Anda boleh menyemaknya dalam HRMS:' + @n + N'{{ActionLink}}'),
        (N'APPLICATION_RECEIVED_HR', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'有候选人提交了申请 {{ApplicationNo}}。请在招聘管理中查看。'),
        (N'APPLICATION_RECEIVED_HR', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Seorang calon telah menghantar permohonan {{ApplicationNo}}. Semaknya dalam Pengurusan Pengambilan.'),
        (N'FILLUP_SUBMITTED', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'申请 {{ApplicationNo}} 已提交员工资料表第 {{SubmissionVersion}} 版。请在招聘管理中查看。'),
        (N'FILLUP_SUBMITTED', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Borang maklumat pekerja versi {{SubmissionVersion}} telah dihantar bagi {{ApplicationNo}}. Semaknya dalam Pengurusan Pengambilan.'),
        (N'PREHIRE_SUBMITTED', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'候选人 {{CandidateName}}（{{ApplicationNo}}）已提交入职前资料表。' + @n + N'' + @n + N'{{ReviewInstructions}}'),
        (N'PREHIRE_SUBMITTED', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Calon {{CandidateName}} ({{ApplicationNo}}) telah menghantar Borang Maklumat Pra-Pekerjaan mereka.' + @n + N'' + @n + N'{{ReviewInstructions}}'),
        (N'OFFER_RESPONSE_RECEIVED', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'候选人对录用通知的回复为：{{Decision}}。请在 HRMS 中查看该申请。'),
        (N'OFFER_RESPONSE_RECEIVED', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Maklum balas calon terhadap tawaran ialah {{Decision}}. Semak permohonan tersebut dalam HRMS.'),
        (N'OFFER_APPROVED', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'录用通知 {{OfferNo}} 已完成所有必要审批，可由人力资源部审核并发送。'),
        (N'OFFER_APPROVED', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Tawaran kerja {{OfferNo}} telah melengkapkan semua kelulusan yang diperlukan dan sedia untuk disemak dan dihantar oleh Sumber Manusia.'),
        (N'OFFER_RETURNED', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'录用通知 {{OfferNo}} 已退回修改：' + @n + N'{{DecisionReason}}'),
        (N'OFFER_RETURNED', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Tawaran kerja {{OfferNo}} telah dikembalikan untuk semakan semula:' + @n + N'{{DecisionReason}}'),
        (N'OFFER_APPROVAL_REJECTED', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'录用通知 {{OfferNo}} 在审批过程中被拒绝：' + @n + N'{{DecisionReason}}'),
        (N'OFFER_APPROVAL_REJECTED', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Tawaran kerja {{OfferNo}} telah ditolak semasa proses kelulusan:' + @n + N'{{DecisionReason}}'),
        (N'INTERVIEW_EVALUATIONS_READY', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'所有必需的面试评估均已提交，可在 HRMS 中作出录用决定。'),
        (N'INTERVIEW_EVALUATIONS_READY', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Semua penilaian temu duga yang diperlukan telah dihantar dan sedia untuk keputusan pengambilan dalam HRMS.'),
        (N'DECISION_OVERDUE_REMINDER', 'zh-CN', N'招聘动态 · {{ApplicationNo}}',
         N'申请 {{ApplicationNo}} 第 {{RoundNo}} 轮面试的录用决定已逾期。请在 HRMS 中查看反馈并记录下一步。'),
        (N'DECISION_OVERDUE_REMINDER', 'ms', N'Makluman pengambilan · {{ApplicationNo}}',
         N'Keputusan pengambilan bagi permohonan {{ApplicationNo}}, temu duga pusingan {{RoundNo}}, telah melepasi tarikh akhir. Semak maklum balas dan rekodkan langkah seterusnya dalam HRMS.'),
        (N'REQUISITION_SUBMITTED', 'zh-CN', N'招聘申请动态 · {{RequisitionNo}}',
         N'招聘申请 {{RequisitionNo}} 有新动态（{{Stage}}）。请登录 HRMS 查看详情。'),
        (N'REQUISITION_SUBMITTED', 'ms', N'Makluman permohonan pengambilan · {{RequisitionNo}}',
         N'Permohonan pengambilan {{RequisitionNo}} mempunyai makluman terkini ({{Stage}}). Log masuk ke HRMS untuk menyemak butirannya.'),
        (N'REQUISITION_DECIDED', 'zh-CN', N'招聘申请动态 · {{RequisitionNo}}',
         N'招聘申请 {{RequisitionNo}} 有新动态（{{Stage}}）。请登录 HRMS 查看详情。'),
        (N'REQUISITION_DECIDED', 'ms', N'Makluman permohonan pengambilan · {{RequisitionNo}}',
         N'Permohonan pengambilan {{RequisitionNo}} mempunyai makluman terkini ({{Stage}}). Log masuk ke HRMS untuk menyemak butirannya.'),
        (N'COMPANY_EMAIL_ISSUED', 'zh-CN', N'您的新公司电子邮件账户及登录步骤 · {{CompanyName}}',
         N'尊敬的 {{CandidateName}}：' + @n + N'' + @n + N'欢迎加入 {{CompanyName}}！人力资源部已处理您的入职前资料，并为您开设了正式的公司电子邮件账户。' + @n + N'' + @n + N'**您的公司电子邮件账户**' + @n + N'{{LoginEmail}}' + @n + N'' + @n + N'**登录步骤**' + @n + N'{{LoginInstructions}}' + @n + N'' + @n + N'登录公司电子邮箱后，请在收件箱中查找 HRMS 密码设置邮件，以启用您的员工门户。' + @n + N'' + @n + N'此致' + @n + N'人力资源与资讯科技团队' + @n + N'{{CompanyName}}'),
        (N'COMPANY_EMAIL_ISSUED', 'ms', N'Akaun E-mel Syarikat Baharu & Langkah Log Masuk Anda · {{CompanyName}}',
         N'{{CandidateName}} yang dihormati,' + @n + N'' + @n + N'Selamat datang ke {{CompanyName}}! Sumber Manusia telah memproses maklumat pra-pekerjaan anda dan mewujudkan akaun e-mel rasmi syarikat anda.' + @n + N'' + @n + N'**Akaun E-mel Syarikat Anda**' + @n + N'{{LoginEmail}}' + @n + N'' + @n + N'**Langkah Log Masuk**' + @n + N'{{LoginInstructions}}' + @n + N'' + @n + N'Setelah anda log masuk ke e-mel syarikat anda, semak peti masuk anda untuk e-mel penetapan kata laluan HRMS bagi mengaktifkan portal pekerja anda.' + @n + N'' + @n + N'Sekian, terima kasih.' + @n + N'Pasukan Sumber Manusia & IT' + @n + N'{{CompanyName}}'),
        (N'WELCOME', 'zh-CN', N'欢迎加入 {{CompanyName}} — 设置您的 HRMS 账户',
         N'尊敬的 {{CandidateName}}：' + @n + N'' + @n + N'欢迎加入 {{CompanyName}}！您的员工档案和 HRMS 登录账户已建立。' + @n + N'' + @n + N'**您的 HRMS 登录电子邮件**' + @n + N'{{LoginEmail}}' + @n + N'' + @n + N'**启用您的 HRMS 账户**' + @n + N'请使用以下安全链接设置密码并登录 HRMS 门户：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'如果设置链接已失效，您可以随时在登录页面使用**忘记密码**申请新链接，或联系人力资源与资讯科技支援部门寻求协助。' + @n + N'' + @n + N'此致' + @n + N'人力资源与资讯科技团队' + @n + N'{{CompanyName}}'),
        (N'WELCOME', 'ms', N'Selamat Datang ke {{CompanyName}} — Sediakan Akaun HRMS Anda',
         N'{{CandidateName}} yang dihormati,' + @n + N'' + @n + N'Selamat datang ke {{CompanyName}}! Profil pekerja dan akaun log masuk HRMS anda telah diwujudkan.' + @n + N'' + @n + N'**E-mel Log Masuk HRMS Anda**' + @n + N'{{LoginEmail}}' + @n + N'' + @n + N'**Aktifkan Akaun HRMS Anda**' + @n + N'Sila gunakan pautan selamat di bawah untuk menetapkan kata laluan anda dan log masuk ke portal HRMS:' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Jika pautan penetapan telah tamat tempoh, anda boleh meminta pautan baharu pada bila-bila masa menggunakan **Lupa kata laluan** di halaman log masuk, atau hubungi Sokongan Sumber Manusia & IT untuk bantuan.' + @n + N'' + @n + N'Sekian, terima kasih.' + @n + N'Pasukan Sumber Manusia & IT' + @n + N'{{CompanyName}}'),
        (N'INTERVIEW_INVITATION', 'zh-CN', N'邀请您选择面试时段 · {{VacancyTitle}}（第 {{RoundNo}} 轮）',
         N'尊敬的 {{CandidateName}}：' + @n + N'' + @n + N'诚邀您预约 {{VacancyTitle}} 职位的面试（第 {{RoundNo}} 轮），面试官为 {{InterviewerName}}。' + @n + N'' + @n + N'请通过此安全链接选择您偏好的 30 分钟面试时段：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'此链接将根据招聘政策失效。选定后，您的面试时段将自动锁定。' + @n + N'' + @n + N'此致' + @n + N'招聘团队'),
        (N'INTERVIEW_INVITATION', 'ms', N'Jemputan untuk memilih slot temu duga anda · {{VacancyTitle}} (Pusingan {{RoundNo}})',
         N'{{CandidateName}} yang dihormati,' + @n + N'' + @n + N'Anda dijemput untuk menjadualkan temu duga bagi jawatan {{VacancyTitle}} (Pusingan {{RoundNo}}) bersama {{InterviewerName}}.' + @n + N'' + @n + N'Sila pilih slot temu duga 30 minit pilihan anda menggunakan pautan selamat ini:' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Pautan ini akan tamat tempoh mengikut polisi pengambilan. Setelah dipilih, slot temu duga anda akan dikunci secara automatik.' + @n + N'' + @n + N'Sekian, terima kasih.' + @n + N'Pasukan Pengambilan'),
        (N'INTERVIEW_APPOINTMENT', 'zh-CN', N'面试预约',
         N'第 {{RoundNo}} 轮面试。' + @n + N'公司时区：{{TimeZone}}' + @n + N'开始：{{StartTime}}' + @n + N'结束：{{EndTime}}' + @n + N'地点：{{Location}}' + @n + N'会议链接：' + @n + N'{{MeetingLink}}' + @n + N'' + @n + N'附件中的日历文件（.ics）将以您当地的时区显示时间。'),
        (N'INTERVIEW_APPOINTMENT', 'ms', N'Janji temu temu duga',
         N'Temu duga pusingan {{RoundNo}}.' + @n + N'Zon waktu syarikat: {{TimeZone}}' + @n + N'Mula: {{StartTime}}' + @n + N'Tamat: {{EndTime}}' + @n + N'Lokasi: {{Location}}' + @n + N'Pautan mesyuarat:' + @n + N'{{MeetingLink}}' + @n + N'' + @n + N'Kalendar yang dilampirkan (.ics) memaparkan masa mengikut zon waktu tempatan anda.'),
        (N'INTERVIEW_CANCELLED', 'zh-CN', N'面试已取消',
         N'第 {{RoundNo}} 轮面试。' + @n + N'公司时区：{{TimeZone}}' + @n + N'开始：{{StartTime}}' + @n + N'结束：{{EndTime}}' + @n + N'地点：{{Location}}' + @n + N'会议链接：' + @n + N'{{MeetingLink}}' + @n + N'' + @n + N'附件中的日历文件（.ics）将以您当地的时区显示时间。'),
        (N'INTERVIEW_CANCELLED', 'ms', N'Temu duga dibatalkan',
         N'Temu duga pusingan {{RoundNo}}.' + @n + N'Zon waktu syarikat: {{TimeZone}}' + @n + N'Mula: {{StartTime}}' + @n + N'Tamat: {{EndTime}}' + @n + N'Lokasi: {{Location}}' + @n + N'Pautan mesyuarat:' + @n + N'{{MeetingLink}}' + @n + N'' + @n + N'Kalendar yang dilampirkan (.ics) memaparkan masa mengikut zon waktu tempatan anda.'),
        (N'WELCOME_ABOARD', 'zh-CN', N'{{EmployeeName}}，欢迎加入 {{CompanyName}}！🎉',
         N'**欢迎加入团队！**' + @n + N'{{EmployeeName}}，您好：' + @n + N'' + @n + N'我们非常高兴欢迎您加入 {{CompanyName}}！' + @n + N'' + @n + N'**聘用与报到详情**' + @n + N'- 职位：{{PositionTitle}}' + @n + N'- 部门：{{DepartmentName}}' + @n + N'- 入职日期：{{StartDate}}' + @n + N'- 报到地点：{{BranchName}} {{BranchAddress}}' + @n + N'- 直属经理：{{ManagerName}}' + @n + N'- 报到时间：上午 9:00' + @n + N'' + @n + N'**首日清单 — 请携带**' + @n + N'- 身份证 / 护照原件，用于身份核实' + @n + N'- 学历证书原件或经认证的副本' + @n + N'- 银行月结单抬头副本（须与所提交的银行账户一致）' + @n + N'- 商务休闲着装' + @n + N'' + @n + N'我们的资讯科技和人力资源团队正在为您准备工作站、登录凭证和迎新礼包。如有任何疑问，请联系人力资源部。' + @n + N'' + @n + N'诚挚问候' + @n + N'{{CompanyName}} 人事团队'),
        (N'WELCOME_ABOARD', 'ms', N'Selamat Datang ke {{CompanyName}}, {{EmployeeName}}! 🎉',
         N'**Selamat Datang ke Pasukan!**' + @n + N'Hai {{EmployeeName}},' + @n + N'' + @n + N'Kami amat gembira mengalu-alukan anda ke {{CompanyName}}!' + @n + N'' + @n + N'**Butiran Pekerjaan & Lapor Diri**' + @n + N'- Jawatan: {{PositionTitle}}' + @n + N'- Jabatan: {{DepartmentName}}' + @n + N'- Tarikh Mula: {{StartDate}}' + @n + N'- Lokasi Lapor Diri: {{BranchName}} {{BranchAddress}}' + @n + N'- Pengurus: {{ManagerName}}' + @n + N'- Waktu Ketibaan: 9:00 pagi' + @n + N'' + @n + N'**Senarai Semak Hari Pertama — Perkara yang Perlu Dibawa**' + @n + N'- MyKad / Pasport asal untuk pengesahan identiti' + @n + N'- Salinan asal atau salinan diperakui sijil kelayakan akademik' + @n + N'- Salinan bahagian atas penyata bank (sepadan dengan akaun bank yang dihantar)' + @n + N'- Pakaian kasual pejabat yang kemas' + @n + N'' + @n + N'Pasukan IT dan Sumber Manusia kami sedang menyediakan stesen kerja, kelayakan log masuk dan pek sambutan anda. Sila hubungi Sumber Manusia jika ada sebarang pertanyaan.' + @n + N'' + @n + N'Salam mesra,' + @n + N'Pasukan Sumber Manusia {{CompanyName}}'),
        (N'NOTIFICATION_RECRUITMENT_UPDATE', 'zh-CN', N'HRMS 通知',
         N'您有一条 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_RECRUITMENT_UPDATE', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_RECRUITMENT_REMINDER', 'zh-CN', N'HRMS 通知',
         N'您有一条需要处理的 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_RECRUITMENT_REMINDER', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini yang memerlukan perhatian. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_LEAVE_UPDATE', 'zh-CN', N'HRMS 通知',
         N'您有一条 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_LEAVE_UPDATE', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_LEAVE_REMINDER', 'zh-CN', N'HRMS 通知',
         N'您有一条需要处理的 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_LEAVE_REMINDER', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini yang memerlukan perhatian. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_PAYROLL_UPDATE', 'zh-CN', N'HRMS 通知',
         N'您有一条 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_PAYROLL_UPDATE', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_PAYROLL_REMINDER', 'zh-CN', N'HRMS 通知',
         N'您有一条需要处理的 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_PAYROLL_REMINDER', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini yang memerlukan perhatian. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_ASSETS_UPDATE', 'zh-CN', N'HRMS 通知',
         N'您有一条 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_ASSETS_UPDATE', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_ASSETS_REMINDER', 'zh-CN', N'HRMS 通知',
         N'您有一条需要处理的 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_ASSETS_REMINDER', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini yang memerlukan perhatian. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_APPRAISAL_UPDATE', 'zh-CN', N'HRMS 通知',
         N'您有一条 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_APPRAISAL_UPDATE', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_APPRAISAL_REMINDER', 'zh-CN', N'HRMS 通知',
         N'您有一条需要处理的 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_APPRAISAL_REMINDER', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini yang memerlukan perhatian. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_GENERAL_UPDATE', 'zh-CN', N'HRMS 通知',
         N'您有一条 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_GENERAL_UPDATE', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_GENERAL_REMINDER', 'zh-CN', N'HRMS 通知',
         N'您有一条需要处理的 HRMS 新动态。请登录查看您的通知：' + @n + N'{{ActionLink}}'),
        (N'NOTIFICATION_GENERAL_REMINDER', 'ms', N'Pemberitahuan HRMS',
         N'Anda mempunyai makluman HRMS terkini yang memerlukan perhatian. Log masuk untuk menyemak pemberitahuan anda:' + @n + N'{{ActionLink}}'),
        (N'TRAINING_REMINDER', 'zh-CN', N'培训提醒 · {{CourseTitle}}',
         N'尊敬的 {{EmployeeName}}：' + @n + N'' + @n + N'{{SupervisorName}} 提醒您完成在 HRMS 学习门户上分配给您的培训课程：' + @n + N'' + @n + N'**课程详情**' + @n + N'- 名称：{{CourseTitle}}' + @n + N'- 类别：{{Category}}' + @n + N'- 进度：{{Progress}}%' + @n + N'- 截止日期：{{DueDate}}' + @n + N'' + @n + N'请登录学习门户完成您的培训：' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'此致' + @n + N'{{SupervisorName}}' + @n + N'HRMS 学习与发展'),
        (N'TRAINING_REMINDER', 'ms', N'Peringatan Latihan · {{CourseTitle}}',
         N'{{EmployeeName}} yang dihormati,' + @n + N'' + @n + N'Ini ialah peringatan daripada {{SupervisorName}} mengenai kursus latihan yang ditugaskan kepada anda di Portal Pembelajaran HRMS:' + @n + N'' + @n + N'**Butiran Kursus**' + @n + N'- Tajuk: {{CourseTitle}}' + @n + N'- Kategori: {{Category}}' + @n + N'- Kemajuan: {{Progress}}%' + @n + N'- Tarikh Akhir: {{DueDate}}' + @n + N'' + @n + N'Sila log masuk ke portal pembelajaran untuk melengkapkan latihan anda:' + @n + N'{{ActionLink}}' + @n + N'' + @n + N'Sekian, terima kasih.' + @n + N'{{SupervisorName}}' + @n + N'Pembelajaran & Pembangunan HRMS')
    ) AS source (code, culture, subject, body)
    ON target.code = source.code AND target.culture = source.culture
    WHEN MATCHED AND (target.subject <> source.subject OR target.body <> source.body) THEN
        UPDATE SET subject = source.subject, body = source.body, updated_at = SYSDATETIMEOFFSET()
    WHEN NOT MATCHED BY TARGET THEN
        INSERT (code, culture, subject, body) VALUES (source.code, source.culture, source.subject, source.body);
    /* Guard against a client that read this file in a non-UTF-8 code page (Chinese would be stored garbled). */
    IF NOT EXISTS (SELECT 1 FROM dbo.system_email_template_defaults
                   WHERE code = N'PASSWORD_RESET' AND culture = 'zh-CN' AND subject = NCHAR(37325)+NCHAR(32622)+NCHAR(24744)+NCHAR(30340)+NCHAR(32)+NCHAR(72)+NCHAR(82)+NCHAR(77)+NCHAR(83)+NCHAR(32)+NCHAR(23494)+NCHAR(30721))
        THROW 56900, 'Chinese text was not read as UTF-8. Re-run this script with UTF-8 input (sqlcmd -f 65001).', 1;
    COMMIT TRANSACTION;
    PRINT 'Built-in Chinese and Malay e-mail templates installed.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
