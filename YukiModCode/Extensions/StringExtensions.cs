using Godot;

namespace YukiMod.YukiModCode.Extensions;

public static class StringExtensions
{
    public static string RemovePrefix(this string value)
    {
        var separatorIndex = value.IndexOf('_', StringComparison.Ordinal);
        return separatorIndex >= 0 && separatorIndex + 1 < value.Length
            ? value[(separatorIndex + 1)..]
            : value;
    }

    private static bool ResourceExists(string path)
    {
        return ResourceLoader.Exists(path) || ResourceLoader.Exists($"res://{path}");
    }

    public static string ImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/{path}";
    }

    public static string CardImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/card_portraits/{path}";
    }

    public static string BigCardImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/card_portraits/big/{path}";
    }

    public static string CardImagePathOrDefault(this string path)
    {
        var targetPath = path.CardImagePath();
        return ResourceExists(targetPath) ? targetPath : "card.png".CardImagePath();
    }

    public static string BigCardImagePathOrDefault(this string path)
    {
        var targetPath = path.BigCardImagePath();
        return ResourceExists(targetPath) ? targetPath : "card.png".BigCardImagePath();
    }

    public static string PowerImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/powers/{path}";
    }

    public static string PowerImagePathOrDefault(this string path)
    {
        var targetPath = path.PowerImagePath();
        return ResourceExists(targetPath) ? targetPath : "power.png".PowerImagePath();
    }

    public static string BigPowerImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/powers/big/{path}";
    }

    public static string BigPowerImagePathOrDefault(this string path)
    {
        var targetPath = path.BigPowerImagePath();
        return ResourceExists(targetPath) ? targetPath : "power.png".BigPowerImagePath();
    }

    public static string PotionImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/potions/{path}";
    }

    public static string PotionImagePathOrDefault(this string path)
    {
        var targetPath = path.PotionImagePath();
        return ResourceExists(targetPath) ? targetPath : "potion.png".PotionImagePath();
    }

    public static string RelicImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/relics/{path}";
    }

    public static string RelicImagePathOrDefault(this string path)
    {
        var targetPath = path.RelicImagePath();
        return ResourceExists(targetPath) ? targetPath : "relic.png".RelicImagePath();
    }

    public static string RelicOutlineImagePathOrDefault(this string path)
    {
        var targetPath = path.RelicImagePath();
        return ResourceExists(targetPath) ? targetPath : "relic_outline.png".RelicImagePath();
    }

    public static string BigRelicImagePath(this string path)
    {
        return $"{MainFile.ModId}/images/relics/big/{path}";
    }

    public static string BigRelicImagePathOrDefault(this string path)
    {
        var targetPath = path.BigRelicImagePath();
        if (ResourceExists(targetPath))
        {
            return targetPath;
        }

        var normalPath = path.RelicImagePath();
        return ResourceExists(normalPath) ? normalPath : "relic.png".BigRelicImagePath();
    }

    public static string CharacterUiPath(this string path)
    {
        return $"{MainFile.ModId}/images/charui/{path}";
    }
}
