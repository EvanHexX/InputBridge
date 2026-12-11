using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text.Json;

internal sealed record TvInput(string Id, string Label, bool? Connected, bool? Active);
internal sealed record TvProfile(string Address, string ClientKey, string Certificate);
internal sealed class TvException(string message, bool permissionDenied = false) : Exception(message)
{
    public bool PermissionDenied { get; } = permissionDenied;
}

internal sealed class WebOsClient : IDisposable
{
    private readonly ClientWebSocket socket = new();
    private int nextId;
    public string Certificate { get; private set; } = "";

    public async Task<string> ConnectAsync(IPAddress address, string? pinnedCertificate,
        string? clientKey, bool allowPairing, CancellationToken cancellationToken)
    {
        socket.Options.Proxy = null;
        socket.Options.RemoteCertificateValidationCallback = (_, cert, _, _) =>
        {
            if (cert is null)
                return false;

            Certificate = cert.GetCertHashString(HashAlgorithmName.SHA256);
            return pinnedCertificate is null ? allowPairing
                : Certificate.Equals(pinnedCertificate, StringComparison.OrdinalIgnoreCase);
        };

        using var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectTimeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await socket.ConnectAsync(new UriBuilder("wss", address.ToString(), 3001).Uri, connectTimeout.Token);
        }
        catch (WebSocketException) when (Certificate.Length != 0 && pinnedCertificate is not null &&
            !Certificate.Equals(pinnedCertificate, StringComparison.OrdinalIgnoreCase))
        {
            throw new TvException("저장된 TV 인증서와 다릅니다. TV와 IP를 확인하세요.");
        }

        await SendAsync("hello", null, new { }, cancellationToken);
        // webOS hello replies have no request ID.
        var hello = await ReceiveMessageAsync(cancellationToken);
        if (Value(hello, "type") != "hello")
            throw new TvException("TV가 webOS 연결 요청에 응답하지 않았습니다.");

        // Newer webOS firmware expects this request before registration.
        var systemId = await SendAsync("request", "ssap://system/getSystemInfo", new { }, cancellationToken);
        await ReceiveAsync(systemId, cancellationToken);

        var registration = new Dictionary<string, object>
        {
            ["forcePairing"] = false,
            ["pairingType"] = "PROMPT",
            ["manifest"] = new
            {
                appVersion = "1.0",
                manifestVersion = 1,
                permissions = new[] { "CONTROL_INPUT_TV", "READ_INPUT_DEVICE_LIST", "LAUNCH", "READ_RUNNING_APPS" }
            }
        };
        if (clientKey is not null)
            registration["client-key"] = clientKey;

        var registrationId = await SendAsync("register", null, registration, cancellationToken);
        while (true)
        {
            var reply = await ReceiveMessageAsync(cancellationToken);
            var replyId = Value(reply, "id");
            if (replyId is not null && replyId != registrationId)
                continue;
            var payload = Payload(reply);
            switch (Value(reply, "type"))
            {
                case "registered":
                    return Value(payload, "client-key") ?? clientKey
                        ?? throw new TvException("TV가 페어링 키를 반환하지 않았습니다.");
                case "response" when Value(payload, "pairingType") == "PROMPT":
                    if (!allowPairing)
                        throw new TvException("TV 연결 허용이 필요합니다. 화면에서 다시 페어링하세요.");
                    break;
                default:
                    throw new TvException("TV 등록이 거부되었습니다. TV의 연결 허용을 확인하고 다시 페어링하세요.");
            }
        }
    }

    public async Task<TvInput[]> GetInputsAsync(CancellationToken cancellationToken)
    {
        var payload = await RequestAsync("tv/getExternalInputList", new { }, cancellationToken);
        if (!payload.TryGetProperty("devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
            throw new TvException("TV에서 HDMI 입력 목록을 읽지 못했습니다.");

        return devices.EnumerateArray()
            .Select(device => new TvInput(Value(device, "id") ?? "", Value(device, "label") ?? "",
                BooleanValue(device, "connected"), BooleanValue(device, "activate")))
            .Where(input => IsHdmiId(input.Id))
            .OrderBy(input => input.Id)
            .ToArray();
    }

    public async Task SwitchAsync(string inputId, CancellationToken cancellationToken)
    {
        if (!IsHdmiId(inputId))
            throw new TvException("HDMI 입력 ID를 확인하세요.");

        try
        {
            await RequestAsync("tv/switchInput", new { inputId }, cancellationToken);
        }
        catch (TvException error) when (error.PermissionDenied)
        {
            // Each physical HDMI port also has a webOS launch target (e.g. HDMI_3 → com.webos.app.hdmi3).
            await RequestAsync("com.webos.applicationManager/launch",
                new { id = HdmiAppId(inputId) }, cancellationToken);
        }
    }

    public async Task<TvInput> SwitchConnectedAsync(string target, CancellationToken cancellationToken)
    {
        var inputs = await GetInputsAsync(cancellationToken);
        var connected = inputs.Where(input => input.Connected is true).ToArray();
        if (connected.Length == 0)
            throw new TvException("연결된 HDMI 입력이 없습니다.");

        if (target != "next")
        {
            var input = connected.FirstOrDefault(input => input.Id == target)
                ?? throw new TvException("선택한 HDMI 입력이 연결되어 있지 않습니다.");
            await SwitchAsync(input.Id, cancellationToken);
            return input;
        }

        var current = inputs.FirstOrDefault(input => input.Active is true);
        if (current is null && connected.Length > 1)
        {
            var foreground = await RequestAsync("com.webos.applicationManager/getForegroundAppInfo", new { }, cancellationToken);
            var appId = Value(foreground, "appId");
            current = inputs.FirstOrDefault(input => HdmiAppId(input.Id) == appId);
        }

        var currentIndex = Array.FindIndex(connected, input => input.Id == current?.Id);
        var next = connected[(currentIndex + 1) % connected.Length];
        if (next.Id != current?.Id)
            await SwitchAsync(next.Id, cancellationToken);
        return next;
    }

    public static bool IsHdmiId(string? value) =>
        value is "HDMI_1" or "HDMI_2" or "HDMI_3" or "HDMI_4";

    private static string HdmiAppId(string inputId) => $"com.webos.app.hdmi{inputId[^1]}";

    private async Task<JsonElement> RequestAsync(string endpoint, object payload, CancellationToken cancellationToken)
    {
        var id = await SendAsync("request", $"ssap://{endpoint}", payload, cancellationToken);
        var reply = await ReceiveAsync(id, cancellationToken);
        var result = Payload(reply);
        if (Value(reply, "type") != "response" || result.ValueKind != JsonValueKind.Object ||
            !result.TryGetProperty("returnValue", out var success) || success.ValueKind != JsonValueKind.True)
        {
            var detail = Value(reply, "error") ?? Value(result, "errorText");
            var permissionDenied = detail is "401" || detail?.StartsWith("401 ", StringComparison.Ordinal) == true
                || (result.ValueKind == JsonValueKind.Object && result.TryGetProperty("errorCode", out var errorCode)
                    && (errorCode.ValueKind == JsonValueKind.String && errorCode.GetString() == "401"
                        || errorCode.ValueKind == JsonValueKind.Number && errorCode.TryGetInt32(out var code) && code == 401));
            throw new TvException(detail is null ? "TV가 요청을 처리하지 못했습니다." : $"TV 응답: {detail}",
                permissionDenied);
        }
        return result;
    }

    private async Task<string> SendAsync(string type, string? uri, object payload, CancellationToken cancellationToken)
    {
        var id = $"inputbridge_{++nextId}";
        var message = new Dictionary<string, object> { ["id"] = id, ["type"] = type, ["payload"] = payload };
        if (uri is not null)
            message["uri"] = uri;
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, cancellationToken);
        return id;
    }

    private async Task<JsonElement> ReceiveAsync(string id, CancellationToken cancellationToken)
    {
        while (true)
        {
            var reply = await ReceiveMessageAsync(cancellationToken);
            if (Value(reply, "id") == id)
                return reply;
        }
    }

    private async Task<JsonElement> ReceiveMessageAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        ValueWebSocketReceiveResult frame;
        do
        {
            frame = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);
            if (frame.MessageType != WebSocketMessageType.Text || message.Length + frame.Count > 256 * 1024)
                throw new TvException("TV가 연결을 닫았거나 잘못된 응답을 보냈습니다.");
            message.Write(buffer, 0, frame.Count);
        }
        while (!frame.EndOfMessage);

        message.Position = 0;
        using var json = await JsonDocument.ParseAsync(message, cancellationToken: cancellationToken);
        if (json.RootElement.ValueKind != JsonValueKind.Object)
            throw new TvException("TV가 잘못된 응답을 보냈습니다.");
        return json.RootElement.Clone();
    }

    private static JsonElement Payload(JsonElement element) =>
        element.TryGetProperty("payload", out var payload) ? payload : default;

    private static string? Value(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool? BooleanValue(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;

    public void Dispose() => socket.Dispose();
}
