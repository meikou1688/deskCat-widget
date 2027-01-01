# 隱私權政策｜Privacy Policy

適用產品：飯糰桌面小工具（Microsoft Store 版）與桌面小工具（DeskWidget，從 GitHub 下載的版本）。兩者是同一個軟體。
發行者：Meikou Live Studio
最後更新：2027-01-01

## 重點

- 本軟體**沒有帳號、沒有廣告、沒有使用分析或遙測**，開發者沒有任何伺服器，收不到也看不到你的資料。
- 你的設定、便利貼、待辦、提醒與通知記錄**只存在你的電腦**。
- 本軟體只有在提供你開啟的功能時，才會直接從你的電腦連到下列公開資料服務；送出的內容只有查詢所需的最少資訊。

## 存在你電腦上的資料

| 資料 | 用途 | 存放方式 |
| --- | --- | --- |
| 設定、便利貼、待辦、提醒、通知記錄 | 顯示與還原你的內容 | 本機的 `settings.json`（GitHub 版在 `%AppData%\DeskWidget`；Microsoft Store 版在應用程式自己的資料夾，解除安裝時一併移除） |
| Google 日曆的「iCal 格式私人網址」 | 讀取你的行程 | 以 Windows DPAPI 加密後存在本機，只有你的 Windows 帳號能解開 |
| 天氣城市的經緯度，或你的位置（四捨五入到小數兩位，約一公里） | 查天氣與空氣品質 | 本機的 `settings.json` |
| 錯誤記錄 `error.log` | 方便你回報問題 | 只在本機，不會自動傳送 |

硬體感測數值（CPU、GPU、記憶體、硬碟、網路速度）與正在播放的曲名只用來顯示在畫面上，不會儲存，也不會傳送到任何地方。

## 位置

只有在你按下「使用我的位置」之後，本軟體才會向 Windows 定位服務要求目前位置，Windows 會先詢問你是否允許。取得的座標會四捨五入到小數兩位才使用，地名在你的電腦上判斷。你可以隨時在本軟體的設定改回手動選擇城市，或在 Windows 的「設定 > 隱私權與安全性 > 位置」關閉本軟體的位置權限。

## 本軟體會連線的服務

這些連線都是從你的電腦直接發出，對方會和任何網站一樣看到你的 IP 位址。本軟體不會附帶任何可識別你個人的資料。

| 服務 | 什麼時候連線 | 送出的內容 |
| --- | --- | --- |
| [Open-Meteo](https://open-meteo.com/en/terms)（天氣、空氣品質、降雨、城市搜尋） | 顯示天氣時 | 你搜尋的城市名稱，或約一公里精度的經緯度 |
| Google 日曆（或你貼上的其他 iCal 網址） | 你連接日曆後 | 向你提供的私人網址要求行程資料 |
| [Frankfurter](https://frankfurter.dev)（匯率） | 開啟「資訊」的匯率時 | 你選擇的幣別 |
| [臺灣證券交易所 OpenAPI](https://openapi.twse.com.tw)（台股收盤價） | 開啟「資訊」的股票時 | 不含個人資料（下載全部上市股票的每日資料，在本機篩選） |
| 新聞 RSS（預設為中央社，另可選公視、央廣，或你自己貼上的網址） | 開啟「資訊」的新聞時 | 不含個人資料；只顯示標題，點標題會用你的瀏覽器開啟原始網站 |
| GitHub（檢查新版本） | **僅 GitHub 版**，每天一次或你按下「檢查更新」時；可以在設定關閉 | 不含個人資料。Microsoft Store 版不會連線到 GitHub 檢查或下載更新，而是由 Microsoft Store 更新 |
| PawnIO 官方發行頁 | **僅 GitHub 版**，而且只在你按下「下載並安裝 PawnIO」時 | 不含個人資料。Microsoft Store 版沒有這個功能 |

各服務如何處理連線記錄，請參考各服務自己的隱私權政策。

## 與第三方分享

本軟體不會販售、出租或分享你的資料。除了上表為了提供功能而直接發出的查詢以外，沒有任何資料離開你的電腦。

## 兒童

本軟體不針對兒童設計，也不會蒐集任何人的個人資料。

## 刪除資料

解除安裝 Microsoft Store 版會一併刪除本機資料。GitHub 版請在解除安裝後刪除 `%AppData%\DeskWidget` 資料夾。要中斷 Google 日曆，在設定按「中斷連接」即可刪除已儲存的網址。

## 政策變更

本政策如有變更，會更新此頁面與上方的「最後更新」日期。

## 聯絡方式

對本政策有疑問，請到 <https://github.com/meikou1688/deskCat-widget/issues> 提出。

---

# Privacy Policy (English)

Product: 飯糰桌面小工具 (the Microsoft Store edition) and 桌面小工具 / DeskWidget (the edition downloaded from GitHub). They are the same software.
Publisher: Meikou Live Studio
Last updated: 2027-01-01

## Summary

- The app has **no accounts, no ads, no analytics and no telemetry**. The developer runs no servers and never receives your data.
- Your settings, sticky notes, to-dos, reminders and notification history are stored **only on your computer**.
- The app contacts the public data services listed below, directly from your computer, only to provide the features you turn on, and sends only the minimum needed for the query.

## Data stored on your computer

- Settings, notes, to-dos, reminders and notification history: in a local `settings.json` file (`%AppData%\DeskWidget` for the GitHub edition; the app's own data folder for the Microsoft Store edition, removed on uninstall).
- Your Google Calendar private iCal address: encrypted with Windows DPAPI and stored locally.
- The coordinates of your weather city or location, rounded to two decimal places (about 1 km).
- An `error.log` file for troubleshooting. It is never sent automatically.

Hardware sensor readings and the title of the currently playing media are only displayed on screen. They are not stored or transmitted.

## Location

The app requests your location from the Windows location service only after you press "使用我的位置" (Use my location), and Windows asks for your permission first. Coordinates are rounded to two decimal places before use, and the place name is resolved on your computer. You can switch back to a manually chosen city in the app's settings at any time, or turn off the app's location permission in Windows Settings > Privacy & security > Location.

## Services the app connects to

These requests go directly from your computer, so each service sees your IP address as any website would. No personally identifying data is attached.

- **Open-Meteo** (weather, air quality, rain forecast, city search): the city name you search for, or coordinates rounded to about 1 km.
- **Google Calendar** (or another iCal address you provide): a request to the private address you entered, to read your events.
- **Frankfurter** (exchange rates): the currencies you selected.
- **Taiwan Stock Exchange OpenAPI** (daily closing prices): no personal data.
- **News RSS feeds** (CNA by default; PTS, RTI, or an address you enter): no personal data. Only headlines are shown; clicking one opens the original site in your browser.
- **GitHub** (update check): **GitHub edition only**; no personal data; can be turned off in settings. The Microsoft Store edition is updated by the Microsoft Store and does not check or download updates from GitHub.
- **PawnIO release page**: **GitHub edition only**, and only when you press the button to download the PawnIO installer. The Microsoft Store edition does not have this feature.

## Sharing

The app does not sell, rent or share your data. Apart from the queries listed above, no data leaves your computer.

## Children

The app is not directed at children and does not collect personal information from anyone.

## Deleting your data

Uninstalling the Microsoft Store edition removes its local data. For the GitHub edition, delete the `%AppData%\DeskWidget` folder after uninstalling. Press "中斷連接" (Disconnect) in settings to delete the stored calendar address.

## Changes

If this policy changes, this page and the "Last updated" date will be updated.

## Contact

Questions about this policy can be raised at <https://github.com/meikou1688/deskCat-widget/issues>.
