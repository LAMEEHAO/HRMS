using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using HrmsLogin.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using HrmsLogin.Services.Localization;

namespace HrmsLogin.Services;

/// <summary>Loads only the selected company's configured logo; never browser cookies or external workbook links.</summary>
public static class CandidateFormLogo
{
    public static async Task<ProcessedPicture?> LoadAsync(HrmsDbContext db, IDataProtectionProvider protection,
        long companyId, string? url, string? webRoot, CancellationToken ct)
    {
        if(string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            byte[] bytes;
            if(ProfileImageService.IsManaged(url))
            {
                var id=Guid.ParseExact(url[15..],"N");
                var image=await db.Set<Models.ProfileImage>().AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id && x.CompanyId==companyId && x.Kind=="COMPANY" && x.EmployeeId==null,ct)
                    ?? throw new InvalidDataException();
                if(image.Content.Length>PictureProcessor.MaxBytes+4096)throw new InvalidDataException();
                bytes=protection.CreateProtector("HRMS.ProfileImages.v1",id.ToString("N")).Unprotect(image.Content);
            }
            else if(url.StartsWith("/uploads/company-logos/",StringComparison.Ordinal))
            {
                if(webRoot==null || url.Contains("..") || url.Contains('%') || url.Contains('\\'))throw new InvalidDataException();
                await using var input=File.OpenRead(Path.Combine(webRoot,url.TrimStart('/')));bytes=await ReadBoundedAsync(input,ct);
            }
            else bytes=await DownloadAsync(url,ct);
            return await PrepareAsync(bytes,ct);
        }
        catch(Exception e) when(e is InvalidDataException or UnauthorizedAccessException or IOException or HttpRequestException or SocketException or CryptographicException or PictureRuleException or PictureBusyException or ArgumentException or InvalidOperationException || e is OperationCanceledException && !ct.IsCancellationRequested)
        { throw new EmployeeRuleException(Loc.T("The current company's logo could not be embedded. Check its image link or upload the logo in Company setup, then download the candidate form again.")); }
    }
    internal static bool IsPublic(IPAddress address)
    {
        if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
        if(address.AddressFamily==AddressFamily.InterNetwork)
        {
            string[] blocked=["0.0.0.0/8","10.0.0.0/8","100.64.0.0/10","127.0.0.0/8","169.254.0.0/16","172.16.0.0/12","192.0.0.0/24","192.0.2.0/24","192.88.99.0/24","192.168.0.0/16","198.18.0.0/15","198.51.100.0/24","203.0.113.0/24","224.0.0.0/3"];
            return !blocked.Any(x=>IPNetwork.Parse(x).Contains(address));
        }
        return IPNetwork.Parse("2000::/3").Contains(address) && !new[]{"2001::/23","2001:db8::/32","2002::/16","3fff::/20"}.Any(x=>IPNetwork.Parse(x).Contains(address));
    }
    private static async Task<byte[]> DownloadAsync(string value,CancellationToken ct)
    {
        if(!Uri.TryCreate(value,UriKind.Absolute,out var uri) || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length>0 || !uri.IsDefaultPort)
            throw new InvalidDataException();
        using var handler=new SocketsHttpHandler { AllowAutoRedirect=false, UseProxy=false, UseCookies=false,
            ConnectCallback=async (context,token)=> {
                var addresses=await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host,token);
                if(addresses.Length==0 || addresses.Any(x=>!IsPublic(x)))throw new HttpRequestException("Logo host must be public.");
                foreach(var address in addresses)
                {
                    var socket=new Socket(address.AddressFamily,SocketType.Stream,ProtocolType.Tcp);
                    try { await socket.ConnectAsync(address,context.DnsEndPoint.Port,token);return new NetworkStream(socket,ownsSocket:true); }
                    catch { socket.Dispose();if(token.IsCancellationRequested)throw; }
                }
                throw new HttpRequestException("Logo host unavailable.");
            } };
        using var client=new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(12) };
        using var response=await client.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct);
        response.EnsureSuccessStatusCode(); // Redirects are never followed to another host/address.
        if(response.Content.Headers.ContentLength>PictureProcessor.MaxBytes)throw new InvalidDataException();
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(12));
        await using var stream=await response.Content.ReadAsStreamAsync(timeout.Token);return await ReadBoundedAsync(stream,timeout.Token);
    }
    private static async Task<byte[]> ReadBoundedAsync(Stream input,CancellationToken ct)
    {
        using var memory=new MemoryStream();var buffer=new byte[8192];int count;
        while((count=await input.ReadAsync(buffer,ct))>0){if(memory.Length+count>PictureProcessor.MaxBytes)throw new InvalidDataException();await memory.WriteAsync(buffer.AsMemory(0,count),ct);}
        return memory.ToArray();
    }
    internal static async Task<ProcessedPicture> PrepareAsync(byte[] bytes,CancellationToken ct)
    {
        using var data=SKData.CreateCopy(bytes);using var codec=SKCodec.Create(data);
        var extension=codec?.EncodedFormat switch { SKEncodedImageFormat.Png=>".png",SKEncodedImageFormat.Jpeg=>".jpg",SKEncodedImageFormat.Webp=>".webp",_=>throw new InvalidDataException() };
        using var stream=new MemoryStream(bytes);var file=new FormFile(stream,0,bytes.Length,"logo","logo"+extension);
        var processed=await PictureProcessor.ProcessAsync(file,new PictureCrop(Fit:true,Wide:true),true,ct);
        using var bitmap=SKBitmap.Decode(processed.Bytes);var left=bitmap.Width;var top=bitmap.Height;var right=-1;var bottom=-1;
        for(var y=0;y<bitmap.Height;y++)for(var x=0;x<bitmap.Width;x++)if(bitmap.GetPixel(x,y).Alpha>0){left=Math.Min(left,x);top=Math.Min(top,y);right=Math.Max(right,x);bottom=Math.Max(bottom,y);}
        if(right<left || bottom<top)throw new InvalidDataException();
        using var cropped=new SKBitmap(right-left+1,bottom-top+1);
        using(var canvas=new SKCanvas(cropped)){canvas.Clear(SKColors.Transparent);using var original=SKImage.FromBitmap(bitmap);canvas.DrawImage(original,new SKRect(left,top,right+1,bottom+1),new SKRect(0,0,cropped.Width,cropped.Height),new SKSamplingOptions(SKFilterMode.Nearest,SKMipmapMode.None));}
        using var image=SKImage.FromBitmap(cropped);using var png=image.Encode(SKEncodedImageFormat.Png,100);
        return new(png.ToArray(),cropped.Width,cropped.Height);
    }
}
