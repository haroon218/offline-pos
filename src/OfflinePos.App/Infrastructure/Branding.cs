using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OfflinePos.Core.Data;

namespace OfflinePos.App.Infrastructure;

/// <summary>The shop logo: the built-in Jutt Workshop tractor, a custom picture, or none.</summary>
public static class Branding
{
    public static string CustomLogoFile => Path.Combine(AppHost.DataFolder, "logo.png");

    private static string Mode => AppHost.Session.Setting(SettingKeys.ShopLogo) switch
    {
        "none" => "none",
        "custom" when File.Exists(CustomLogoFile) => "custom",
        _ => "builtin"
    };

    public static ImageSource? ScreenLogo() => Mode switch
    {
        "none" => null,
        "custom" => LoadCustom(),
        _ => Application.Current?.TryFindResource("Logo.Mark") as ImageSource
    };

    /// <summary>Black and white version for thermal receipts.</summary>
    public static ImageSource? ReceiptLogo() => Mode switch
    {
        "none" => null,
        "custom" => LoadCustom(gray: true),
        _ => Application.Current?.TryFindResource("Logo.Mono") as ImageSource
    };

    private static ImageSource? LoadCustom(bool gray = false)
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            bmp.UriSource = new Uri(CustomLogoFile);
            bmp.DecodePixelWidth = 400;
            bmp.EndInit();
            bmp.Freeze();
            if (!gray) return bmp;
            var g = new FormatConvertedBitmap(bmp, PixelFormats.Gray8, null, 0);
            g.Freeze();
            return g;
        }
        catch (Exception ex)
        {
            Ui.LogError(ex);
            return null;
        }
    }

    /// <summary>Copies a picture the user picked into the data folder (so backups and moves keep it).</summary>
    public static void SetCustomLogo(string sourceFile)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(sourceFile);
        bmp.DecodePixelWidth = 600;
        bmp.EndInit();
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(CustomLogoFile);
        enc.Save(fs);
    }
}
