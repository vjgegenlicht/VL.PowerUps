using VL.PowerUps.Core;

namespace VL.PowerUps.Inventory;

/// <summary>Pictures of 8 x 8 pixels for the slots.</summary>
static class PixelIcons
{
    static readonly Dictionary<PowerUpInfo, ulong> s_icons = new()
    {
        [PowerUpInfo.Minimap] = Read("########", "#......#", "#.####.#", "#.#..#.#", "#.####.#", "#......#", "#...##.#", "########"),
        [PowerUpInfo.TabDeck] = Read("...#####", "...#...#", "######.#", "#....#.#", "#....###", "#....#..", "#....#..", "######.."),
        [PowerUpInfo.FastTravel] = Read("#..#....", "##.##...", ".##.##..", "..##.##.", "..##.##.", ".##.##..", "##.##...", "#..#...."),
        [PowerUpInfo.SavePoint] = Read("#######.", "#.###.##", "#.###..#", "#......#", "#.####.#", "#.#..#.#", "#.#..#.#", "########"),
        [PowerUpInfo.Respawn] = Read("..####.#", ".#....##", "#....###", "#.......", "#......#", "#......#", ".#....#.", "..####.."),
        [PowerUpInfo.Cooldown] = Read("########", ".#....#.", "..#..#..", "...##...", "...##...", "..#..#..", ".#.##.#.", "########"),
        [PowerUpInfo.Playtime] = Read(".######.", "#...#..#", "#...#..#", "#...#..#", "#...####", "#......#", "#......#", ".######."),
        [PowerUpInfo.HighScore] = Read("########", "#.####.#", "#.####.#", ".######.", "..####..", "...##...", "...##...", "..####.."),
    };

    public static readonly ulong Settings = Read("...##...", ".######.", ".##..##.", "##....##", "##....##", ".##..##.", ".######.", "...##...");

    public static ulong Of(PowerUpInfo powerUp) => s_icons.GetValueOrDefault(powerUp);

    static ulong Read(params string[] rows) => string.Concat(rows).Aggregate(0ul, (bits, c) => bits << 1 | (c == '#' ? 1ul : 0));
}
