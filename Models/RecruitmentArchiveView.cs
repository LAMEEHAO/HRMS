namespace HrmsLogin.Models;
public sealed record RecruitmentArchiveView(string Role,string Section,string? View,int Active,int History,int Archived,int All,bool CanManage);
