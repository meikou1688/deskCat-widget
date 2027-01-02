using Windows.Devices.Geolocation;

namespace DeskWidget;

/// <summary>
/// 用 Windows 內建的定位服務取得目前位置，給天氣使用。
/// 只在使用者按下「使用我的位置」之後才會詢問 Windows；座標四捨五入到小數兩位（約一公里）才使用，
/// 地名用內建的縣市對照表在本機判斷，不會為了查地名把座標送到其他服務。
/// 天氣本來就要把座標送到 Open-Meteo 才查得到預報，送出的同樣是四捨五入後的座標。
/// </summary>
public static class LocationService
{
    public record Result(bool Ok, double Latitude, double Longitude, string Name, string Message);

    public static async Task<Result> LocateAsync()
    {
        try
        {
            var access = await Geolocator.RequestAccessAsync();
            if (access != GeolocationAccessStatus.Allowed)
                return new(false, 0, 0, "", StoreEdition.IsStore
                    ? "Windows 沒有允許取得位置。請到 Windows 的「設定 > 隱私權與安全性 > 位置」，打開「定位服務」並允許飯糰桌面小工具存取位置，再按一次。"
                    : "Windows 沒有允許取得位置。請到 Windows 的「設定 > 隱私權與安全性 > 位置」，打開「定位服務」和「讓傳統型應用程式存取您的位置」，再按一次。");

            var locator = new Geolocator { DesiredAccuracyInMeters = 3000 };
            var pos = await locator.GetGeopositionAsync(TimeSpan.FromMinutes(30), TimeSpan.FromSeconds(20));
            double lat = Math.Round(pos.Coordinate.Point.Position.Latitude, 2);
            double lon = Math.Round(pos.Coordinate.Point.Position.Longitude, 2);
            return new(true, lat, lon, PlaceName(lat, lon), "");
        }
        catch (UnauthorizedAccessException)
        {
            return new(false, 0, 0, "", "Windows 沒有允許取得位置。請到 Windows 的「設定 > 隱私權與安全性 > 位置」打開定位服務，再按一次。");
        }
        catch (Exception ex)
        {
            App.Log(ex);
            return new(false, 0, 0, "", "這台電腦目前取不到位置（可能沒有連上網路或 Wi-Fi）。可以稍後再試，或改用下面的城市搜尋。");
        }
    }

    // 臺灣各縣市的大約中心點，用來把座標換成看得懂的地名
    private static readonly (string Name, double Lat, double Lon)[] Places =
    {
        ("基隆市", 25.13, 121.74), ("台北市", 25.04, 121.56), ("新北市", 25.01, 121.46), ("桃園市", 24.99, 121.30),
        ("新竹市", 24.80, 120.97), ("新竹縣", 24.70, 121.13), ("苗栗縣", 24.56, 120.82), ("台中市", 24.15, 120.67),
        ("彰化縣", 24.05, 120.52), ("南投縣", 23.91, 120.69), ("雲林縣", 23.71, 120.43), ("嘉義市", 23.48, 120.45),
        ("嘉義縣", 23.46, 120.33), ("台南市", 23.00, 120.21), ("高雄市", 22.63, 120.30), ("屏東縣", 22.67, 120.49),
        ("宜蘭縣", 24.75, 121.75), ("花蓮縣", 23.98, 121.60), ("台東縣", 22.76, 121.14), ("澎湖縣", 23.57, 119.58),
        ("金門縣", 24.44, 118.32), ("連江縣", 26.16, 119.95),
    };

    /// <summary>離哪個縣市中心最近就顯示哪個（40 公里內）；不在臺灣附近時顯示座標。</summary>
    public static string PlaceName(double lat, double lon)
    {
        string best = "";
        double bestKm = double.MaxValue;
        foreach (var p in Places)
        {
            double dy = (lat - p.Lat) * 111.0, dx = (lon - p.Lon) * 111.0 * Math.Cos(lat * Math.PI / 180);
            double km = Math.Sqrt(dx * dx + dy * dy);
            if (km < bestKm) { bestKm = km; best = p.Name; }
        }
        return bestKm <= 40 ? $"{best}附近" : $"目前位置（{lat:0.00}, {lon:0.00}）";
    }
}
