using System;
using System.Collections.Generic;

namespace MinecraftConnectTool.ViewModels.Pages;

internal static class UiLogText
{
    public static string Create(Queue<string> entries, int entryLength, string prefix)
    {
        return string.Create(entryLength + prefix.Length, (entries, prefix), static (text, state) =>
        {
            state.prefix.AsSpan().CopyTo(text);
            text = text[state.prefix.Length..];
            foreach (var entry in state.entries)
            {
                entry.AsSpan().CopyTo(text);
                text = text[entry.Length..];
            }
        });
    }
}
