using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Reflection;
using System.Text.Json;

var store = new TvProfileStore();
if (args.FirstOrDefault() == "--switch")
    return await RunSwitchCommandAsync(args);

var builder = WebApplication.CreateSlimBuilder();
builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
var app = builder.Build();
using var tvOperation = new SemaphoreSlim(1);

using var page = Assembly.GetExecutingAssembly().GetManifestResourceStream("InputBridge.Dashboard.html")
    ?? throw new InvalidOperationException("Dashboard resource missing.");
using var reader = new StreamReader(page);
var dashboard = await reader.ReadToEndAsync();

app.Use(async (context, next) =>
{
    if (context.Request.Host.Host != "127.0.0.1" ||
        context.Request.Host.Port != context.Connection.LocalPort ||
        (context.Request.Path.StartsWithSegments("/api") && context.Request.Headers["X-InputBridge"] != "1"))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.ContentSecurityPolicy =
        "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; " +
        "connect-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'";
    await next(context);
});

app.MapGet("/", () => Results.Content(dashboard, "text/html; charset=utf-8"));
app.MapGet("/api/profile", async (CancellationToken cancellationToken) =>
    await WithTvAsync(async ct =>
    {
        var profile = await store.LoadAsync(ct);
        return Results.Ok(new { address = profile?.Address });
    }, cancellationToken));

app.MapGet("/api/discover", async (CancellationToken cancellationToken) =>
    Results.Ok(new { devices = await TvDiscovery.SearchAsync(cancellationToken) }));

app.MapPost("/api/pair", async (PairRequest request, CancellationToken cancellationToken) =>
    await WithTvAsync(async ct =>
    {
        if (!TvProfileStore.TryParseAddress(request.Address?.Trim(), out var address))
            return Results.BadRequest(new { error = "TV의 로컬 IPv4 주소를 입력하세요. 예 192.168.0.42" });

        var previous = await store.LoadAsync(ct);
        var certificate = previous?.Address == address.ToString() ? previous.Certificate : null;
        using var tv = new WebOsClient();
        var clientKey = await tv.ConnectAsync(address, certificate, null, true, ct);
        var inputs = await tv.GetInputsAsync(ct);
        await store.SaveAsync(new TvProfile(address.ToString(), clientKey, tv.Certificate), ct);
        return Results.Ok(new { inputs });
    }, cancellationToken, 60));

app.MapGet("/api/inputs", async (CancellationToken cancellationToken) =>
    await WithTvAsync(async ct =>
    {
        using var tv = await ConnectSavedTvAsync(ct);
        return Results.Ok(new { inputs = await tv.GetInputsAsync(ct) });
    }, cancellationToken));

app.MapPost("/api/switch", async (SwitchRequest request, CancellationToken cancellationToken) =>
    await WithTvAsync(async ct =>
    {
        if (!WebOsClient.IsHdmiId(request.InputId))
            return Results.BadRequest(new { error = "HDMI 입력 ID를 확인하세요." });

        using var tv = await ConnectSavedTvAsync(ct);
        await tv.SwitchAsync(request.InputId!, ct);
        return Results.Ok();
    }, cancellationToken));

app.MapPost("/api/switch-connected", async (SwitchRequest request, CancellationToken cancellationToken) =>
    await WithTvAsync(async ct =>
    {
        if (request.InputId is not { } target || !IsSwitchTarget(target))
            return Results.BadRequest(new { error = "HDMI 입력 ID를 확인하세요." });

        using var tv = await ConnectSavedTvAsync(ct);
        return Results.Ok(await tv.SwitchConnectedAsync(target, ct));
    }, cancellationToken));

await app.StartAsync();
var url = app.Urls.Single();
Console.WriteLine($"InputBridge  {url}");
Console.WriteLine("Ctrl+C로 종료합니다.");
if (!args.Contains("--no-browser", StringComparer.Ordinal))
{
    try
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
    catch (Exception error) when (error is System.ComponentModel.Win32Exception or InvalidOperationException)
    {
        Console.WriteLine("위 주소를 브라우저에서 여세요.");
    }
}
await app.WaitForShutdownAsync();
return 0;

static bool IsSwitchTarget(string target) => target == "next" || WebOsClient.IsHdmiId(target);

async Task<int> RunSwitchCommandAsync(string[] arguments)
{
    if (arguments.Length != 2 || !IsSwitchTarget(arguments[1]))
    {
        Console.Error.WriteLine("사용법: InputBridge --switch next|HDMI_1|HDMI_2|HDMI_3|HDMI_4");
        return 2;
    }

    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
    try
    {
        using var tv = await ConnectSavedTvAsync(timeout.Token);
        var selected = await tv.SwitchConnectedAsync(arguments[1], timeout.Token);
        Console.WriteLine($"{selected.Id} · {selected.Label}");
        return 0;
    }
    catch (TvException error)
    {
        Console.Error.WriteLine(error.PermissionDenied
            ? "TV에 요청 권한이 없습니다. InputBridge에서 다시 페어링하고 TV에서 연결을 허용하세요."
            : error.Message);
    }
    catch (Exception error) when (error is WebSocketException or OperationCanceledException)
    {
        Console.Error.WriteLine("TV에 연결하거나 응답을 받지 못했습니다. 전원과 네트워크를 확인하세요.");
    }
    catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine("TV 응답 또는 로컬 TV 설정을 확인하세요.");
    }
    return 1;
}

async Task<WebOsClient> ConnectSavedTvAsync(CancellationToken ct)
{
    var profile = await store.LoadAsync(ct) ?? throw new TvException("먼저 TV를 페어링하세요.");
    var tv = new WebOsClient();
    try
    {
        await tv.ConnectAsync(IPAddress.Parse(profile.Address), profile.Certificate, profile.ClientKey, false, ct);
        return tv;
    }
    catch
    {
        tv.Dispose();
        throw;
    }
}

async Task<IResult> WithTvAsync(Func<CancellationToken, Task<IResult>> operation,
    CancellationToken requestAborted, int timeoutSeconds = 12)
{
    if (!await tvOperation.WaitAsync(0, requestAborted))
        return Results.Conflict(new { error = "다른 TV 요청이 진행 중입니다." });

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(requestAborted);
    timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
    try
    {
        return await operation(timeout.Token);
    }
    catch (TvException error) when (error.PermissionDenied)
    {
        return Results.Json(new
        {
            error = "TV가 요청 권한을 거부했습니다. TV 연결 설정에서 다시 페어링하고 TV에서 연결을 허용하세요.",
            permissionDenied = true
        }, statusCode: 502);
    }
    catch (TvException error)
    {
        return Results.Json(new { error = error.Message }, statusCode: 502);
    }
    catch (WebSocketException)
    {
        return Results.Json(new { error = "TV에 연결할 수 없습니다. 전원, IP, 로컬 네트워크를 확인하세요." }, statusCode: 502);
    }
    catch (OperationCanceledException) when (!requestAborted.IsCancellationRequested)
    {
        return Results.Json(new { error = "TV 응답 시간이 초과되었습니다. 연결 허용 화면과 네트워크를 확인하세요." }, statusCode: 504);
    }
    catch (JsonException)
    {
        return Results.Json(new { error = "TV 응답 또는 저장된 설정 형식이 올바르지 않습니다." }, statusCode: 502);
    }
    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
    {
        return Results.Json(new { error = "로컬 TV 설정을 읽거나 저장하지 못했습니다." }, statusCode: 500);
    }
    finally
    {
        tvOperation.Release();
    }
}

internal sealed record PairRequest(string? Address);
internal sealed record SwitchRequest(string? InputId);
