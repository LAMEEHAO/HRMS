using System.Security.Claims;
using HrmsLogin.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace HRMS.Tests;

public class RequestPermissionSnapshotTests
{
    static ClaimsPrincipal User(string id="1",string company="10") => new(new ClaimsIdentity([
        new Claim(ClaimTypes.NameIdentifier,id), new Claim("company_id",company),new Claim(ClaimTypes.Role,"EMPLOYEE")],"test"));

    [Fact]
    public async Task Repeated_and_overlapping_checks_share_one_lookup_in_one_request()
    {
        var http=new DefaultHttpContext();int calls=0;var gate=new TaskCompletionSource<int>();
        Task<int> Load(){calls++;return gate.Task;}
        var key=RequestPermissionSnapshot.Key(User(),0,true);
        var a=RequestPermissionSnapshot.GetAsync(http,key,Load,default);
        var b=RequestPermissionSnapshot.GetAsync(http,key,Load,default);
        Assert.Equal(1,calls);gate.SetResult(42);Assert.Equal(42,await a);Assert.Equal(42,await b);
        Assert.Equal(42,await RequestPermissionSnapshot.GetAsync(http,key,Load,default));Assert.Equal(1,calls);
    }

    [Fact]
    public async Task Next_request_reads_fresh_permissions_including_revocation()
    {
        var key=RequestPermissionSnapshot.Key(User(),0,true);bool allowed=true;int calls=0;
        Task<bool> Load(){calls++;return Task.FromResult(allowed);}
        Assert.True(await RequestPermissionSnapshot.GetAsync(new DefaultHttpContext(),key,Load,default));
        allowed=false;
        Assert.False(await RequestPermissionSnapshot.GetAsync(new DefaultHttpContext(),key,Load,default));Assert.Equal(2,calls);
    }

    [Fact]
    public async Task Company_user_claim_and_invalidation_changes_reload_within_request()
    {
        var http=new DefaultHttpContext();var user=User();int calls=0;Task<int> Load()=>Task.FromResult(++calls);
        var keys=new[]{RequestPermissionSnapshot.Key(user,0,true),RequestPermissionSnapshot.Key(User(company:"20"),0,true),
            RequestPermissionSnapshot.Key(User(id:"2"),0,true),RequestPermissionSnapshot.Key(user,1,true),RequestPermissionSnapshot.Key(user,1,false)};
        foreach(var key in keys)await RequestPermissionSnapshot.GetAsync(http,key,Load,default);
        ((ClaimsIdentity)user.Identity!).AddClaim(new Claim("employee_id","55"));
        await RequestPermissionSnapshot.GetAsync(http,RequestPermissionSnapshot.Key(user,0,true),Load,default);
        Assert.Equal(6,calls);
    }

    [Fact]
    public async Task Failed_lookup_does_not_stick_and_missing_context_never_caches()
    {
        var http=new DefaultHttpContext();int calls=0;
        Task<int> Load(){calls++;return calls==1?Task.FromException<int>(new InvalidOperationException()):Task.FromResult(2);}
        await Assert.ThrowsAsync<InvalidOperationException>(()=>RequestPermissionSnapshot.GetAsync(http,"key",Load,default));
        Assert.Equal(2,await RequestPermissionSnapshot.GetAsync(http,"key",Load,default));
        await RequestPermissionSnapshot.GetAsync<int>(null,"key",Load,default);await RequestPermissionSnapshot.GetAsync<int>(null,"key",Load,default);
        Assert.Equal(4,calls);
    }

    [Fact]
    public async Task Cancellation_never_returns_cached_permissions()
    {
        var http=new DefaultHttpContext();await RequestPermissionSnapshot.GetAsync(http,"key",()=>Task.FromResult(true),default);
        using var cancel=new CancellationTokenSource();cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>RequestPermissionSnapshot.GetAsync(http,"key",()=>Task.FromResult(true),cancel.Token));
    }
    [Fact]
    public async Task Cancelled_waiter_does_not_start_a_second_concurrent_database_lookup()
    {
        var http=new DefaultHttpContext();var gate=new TaskCompletionSource<bool>();int calls=0;
        Task<bool> Load(){calls++;return gate.Task;}
        using var cancel=new CancellationTokenSource();
        var waiting=RequestPermissionSnapshot.GetAsync(http,"key",Load,cancel.Token);cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>waiting);
        var next=RequestPermissionSnapshot.GetAsync(http,"key",Load,default);
        Assert.Equal(1,calls);gate.SetResult(false);Assert.False(await next);
    }

}
