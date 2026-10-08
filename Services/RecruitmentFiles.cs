using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;

namespace HrmsLogin.Services;

public sealed record StoredRecruitmentFile(string Key, string Name, string ContentType, string Checksum, string Scan);
public interface IRecruitmentFileStorage
{
    Task<StoredRecruitmentFile> StoreAsync(IFormFile file, CancellationToken ct);
    Stream Read(string key);
    Task<bool> ScanAsync(string key,CancellationToken ct);
    void RemoveUncommitted(string key);
}
public interface IRecruitmentFileScanner { Task<bool> IsCleanAsync(string path, CancellationToken ct); }
// A configured scanner must return 0 for clean. No shell, uploaded arguments or public URL fetching.
public sealed class CommandRecruitmentFileScanner(IConfiguration config, IHostEnvironment? environment = null) : IRecruitmentFileScanner
{
    public async Task<bool> IsCleanAsync(string path, CancellationToken ct)
    {
        var command = config["Recruitment:Files:ScannerPath"];
        // Production remains fail-closed. For a developer workstation only, an explicit
        // setting may rely on the signature/MIME/size/OOXML checks performed before the
        // private file is written. This keeps local document review usable without
        // silently weakening a deployed HRMS server.
        if (string.IsNullOrWhiteSpace(command))
            return environment?.IsDevelopment() == true
                && config.GetValue("Recruitment:Files:AllowValidatedDownloadsWithoutScanner", false);
        using var process = new Process { StartInfo = new ProcessStartInfo(command) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        process.StartInfo.ArgumentList.Add("--no-summary"); process.StartInfo.ArgumentList.Add(path);
        process.Start();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token); var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try { await process.WaitForExitAsync(timeout.Token); await Task.WhenAll(output,error); return process.ExitCode == 0; }
        catch { if (!process.HasExited) process.Kill(true); throw; }
    }
}
public sealed class LocalRecruitmentFileStorage(IWebHostEnvironment environment, IConfiguration config, IRecruitmentFileScanner scanner) : IRecruitmentFileStorage
{
    private string DirectoryPath
    {
        get
        {
            var path=Path.GetFullPath(config["Recruitment:Files:Path"] ?? Path.Combine(environment.ContentRootPath,"App_Data","recruitment-files"));
            var web=Path.GetFullPath(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath,"wwwroot"));
            if(path==web||path.StartsWith(web+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new EmployeeRuleException("Recruitment file storage must be outside the public web directory.");
            return path;
        }
    }
    private string PathFor(string key)
    {
        if(!System.Text.RegularExpressions.Regex.IsMatch(key,"^[a-f0-9]{32}\\.(pdf|doc|docx|jpg|png)$"))throw new EmployeeRuleException("Document unavailable.");
        return Path.Combine(DirectoryPath,key);
    }
    public async Task<StoredRecruitmentFile> StoreAsync(IFormFile file,CancellationToken ct)
    {
        if(file.Length<8||file.Length>5*1024*1024)throw new EmployeeRuleException("Choose a document no larger than 5 MB.");
        using var buffer=new MemoryStream();await file.CopyToAsync(buffer,ct);var bytes=buffer.ToArray();
        var extension=Path.GetExtension(file.FileName).ToLowerInvariant();if(extension==".jpeg")extension=".jpg";
        var type=extension switch {".pdf"=>"application/pdf",".doc"=>"application/msword",".docx"=>"application/vnd.openxmlformats-officedocument.wordprocessingml.document",".jpg"=>"image/jpeg",".png"=>"image/png",_=>""};
        var valid=extension switch {".pdf"=>bytes.AsSpan(0,5).SequenceEqual("%PDF-"u8),".doc"=>bytes.AsSpan(0,8).SequenceEqual(new byte[]{0xd0,0xcf,0x11,0xe0,0xa1,0xb1,0x1a,0xe1}),".docx"=>IsDocx(bytes),".jpg"=>bytes[0]==0xff&&bytes[1]==0xd8&&bytes[2]==0xff,".png"=>bytes.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),_=>false};
        if(!valid||file.ContentType!=type)throw new EmployeeRuleException("File type, extension and contents must match. Use PDF, DOC, DOCX, JPG or PNG.");
        var key=Guid.NewGuid().ToString("N")+extension;var path=PathFor(key);
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            await File.WriteAllBytesAsync(path,bytes,ct);
        }
        catch(Exception exception) when(exception is IOException or UnauthorizedAccessException)
        {
            throw new EmployeeRuleException("Document storage is temporarily unavailable. Please contact HR or the system administrator.");
        }
        bool clean=false;
        try{clean=await scanner.IsCleanAsync(path,ct);}
        catch(OperationCanceledException)when(ct.IsCancellationRequested){File.Delete(path);throw;}
        catch(Exception){/* Keep quarantined on scanner failure/timeout; do not expose scanner output. */}
        var name=new string(Path.GetFileName(file.FileName.Replace('\\','/')).Where(c=>!char.IsControl(c)).ToArray());if(name.Length>200)name=name[..200];
        return new(key,name,type,Convert.ToHexString(SHA256.HashData(bytes)),clean?"clean":"quarantined");
    }
    private static bool IsDocx(byte[] bytes)
    {
        try{using var zip=new ZipArchive(new MemoryStream(bytes));return zip.Entries.Count<500&&zip.Entries.Sum(e=>e.Length)<50*1024*1024&&zip.GetEntry("[Content_Types].xml")!=null&&zip.GetEntry("word/document.xml")!=null&&!zip.Entries.Any(e=>e.FullName.Contains("vbaProject",StringComparison.OrdinalIgnoreCase));}catch(InvalidDataException){return false;}
    }
    public Stream Read(string key)=>File.OpenRead(PathFor(key));
    public Task<bool> ScanAsync(string key,CancellationToken ct)=>scanner.IsCleanAsync(PathFor(key),ct);
    public void RemoveUncommitted(string key)=>File.Delete(PathFor(key));
}

public interface IJobBoardPublisher { bool IsManual { get; } }
public sealed class ManualJobBoardPublisher : IJobBoardPublisher { public bool IsManual => true; }
public interface IMeetingProvider { string? ValidateLink(string? link); }
public sealed class ManualMeetingProvider : IMeetingProvider { public string? ValidateLink(string? link) { RecruitmentRules.Https(link);return link; } }
public interface IMailboxProvisioner { bool RequiresManualTask { get; } }
public sealed class ManualMailboxProvisioner : IMailboxProvisioner { public bool RequiresManualTask => true; }
