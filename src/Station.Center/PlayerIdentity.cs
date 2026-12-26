// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
using System.Text.RegularExpressions;

static class PlayerIdentity
{
    const string ClassifiedSuffix = "@classified";
    static readonly Regex Classified = new(@"\A([1-9][0-9]{0,18})(?:@classified)?\z", RegexOptions.CultureInvariant);

    public static string? ClassifiedKey(string value)
    {
        var match = Classified.Match(value);
        return match.Success ? match.Groups[1].Value + ClassifiedSuffix : null;
    }

    public static string ForGame(string value, string game)
    {
        var player = value.Trim();
        if (game == "classified") return ClassifiedKey(player) ?? throw new Problem(400, "请输入数字玩家 UID");
        if (player.EndsWith(ClassifiedSuffix, StringComparison.OrdinalIgnoreCase))
            throw new Problem(400, "玩家身份与逻辑服游戏类型不符");
        return player;
    }

    public static string Display(string value) => value.EndsWith(ClassifiedSuffix, StringComparison.Ordinal)
        ? value[..^ClassifiedSuffix.Length] : value;
}
