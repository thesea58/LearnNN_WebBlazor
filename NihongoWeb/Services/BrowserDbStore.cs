using Microsoft.JSInterop;

namespace NihongoWeb.Services;

/// <summary>
/// Browser IndexedDB persistence bridge for storing NihongoWeb datasets and learner progress locally without a backend.
/// <para>VN: Cầu nối lưu trữ IndexedDB trên trình duyệt giúp lưu dữ liệu Kanji/JLPT và tiến độ học tập mà không cần máy chủ.</para>
/// </summary>
public sealed class BrowserDbStore(IJSRuntime jsRuntime) : IAsyncDisposable
{
    private IJSObjectReference? _module;

    private sealed record SetItemResult(bool Ok, string? Backend, string? Error);

    private async Task<IJSObjectReference> GetModuleAsync()
    {
        _module ??= await jsRuntime.InvokeAsync<IJSObjectReference>("import", "./nihongo-db.js");
        return _module;
    }

    public async Task<string?> GetStringAsync(string key)
    {
        var module = await GetModuleAsync();
        return await module.InvokeAsync<string?>("getItem", key);
    }

    public async Task SetStringAsync(string key, string value)
    {
        var module = await GetModuleAsync();
        var result = await module.InvokeAsync<SetItemResult>("setItem", key, value);
        if (!result.Ok)
        {
            throw new InvalidOperationException($"Không thể lưu dữ liệu vào bộ nhớ trình duyệt ({result.Error ?? "unknown error"}).");
        }
    }

    public async Task RemoveAsync(string key)
    {
        var module = await GetModuleAsync();
        await module.InvokeVoidAsync("removeItem", key);
    }

    public async Task ClearAllAsync()
    {
        var module = await GetModuleAsync();
        await module.InvokeVoidAsync("clearAll");
    }

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            try
            {
                await _module.DisposeAsync();
            }
            catch
            {
                // Ignore JS runtime disposal errors
            }
        }
    }
}
