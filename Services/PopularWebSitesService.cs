using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace MacDockLauncher.Services;

public sealed record PopularWebSite(
    string Title,
    string Url,
    string Domain,
    string Category,
    string Keywords,
    string PrimaryHex,
    string SecondaryHex,
    string Glyph,
    string ForegroundHex = "#FFFFFF");

/// <summary>
/// 日本でアクセスの多い定番Webサイト約100件をカテゴリ別＆高解像度ベクターアイコン付きで内蔵するカタログサービスやで。
/// ブラウザからURLをドロップした際のドメイン自動照合にも使われるで！
/// </summary>
public static class PopularWebSitesService
{
    public const string CatSearch = "🔍 検索・ポータル";
    public const string CatAiDev = "🤖 AI・開発";
    public const string CatSns = "💬 SNS・コミュニティ";
    public const string CatMedia = "🎬 動画・音楽・エンタメ";
    public const string CatShopping = "🛒 ショッピング";
    public const string CatWork = "💼 仕事・クラウド";
    public const string CatNews = "📰 ニュース・天気・交通";
    public const string CatLifeFinance = "🏦 金融・配送・行政";

    private static readonly ConcurrentDictionary<string, ImageSource> BrandIconCache = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Categories { get; } = new[]
    {
        CatSearch,
        CatAiDev,
        CatSns,
        CatMedia,
        CatShopping,
        CatWork,
        CatNews,
        CatLifeFinance
    };

    public static IReadOnlyList<PopularWebSite> AllSites { get; } = new[]
    {
        // --- 🔍 検索・ポータル (13) ---
        new PopularWebSite("Google", "https://www.google.co.jp/", "google.co.jp", CatSearch, "ぐーぐる 検索 search", "#2563EB", "#4285F4", "G"),
        new PopularWebSite("Yahoo! JAPAN", "https://www.yahoo.co.jp/", "yahoo.co.jp", CatSearch, "やふー ヤフー ポータル", "#DC2626", "#FF0033", "Y!"),
        new PopularWebSite("Bing", "https://www.bing.com/", "bing.com", CatSearch, "びんぐ 検索 microsoft", "#0284C7", "#00B4D8", "b"),
        new PopularWebSite("DuckDuckGo", "https://duckduckgo.com/", "duckduckgo.com", CatSearch, "だっくだっくごー 検索", "#DE5833", "#F97316", "D"),
        new PopularWebSite("Wikipedia 日本語", "https://ja.wikipedia.org/", "ja.wikipedia.org", CatSearch, "うぃきぺでぃあ 百科事典 wiki", "#334155", "#64748B", "W"),
        new PopularWebSite("価格.com", "https://kakaku.com/", "kakaku.com", CatSearch, "かかくこむ 比較 レビュー", "#1D4ED8", "#3B82F6", "価"),
        new PopularWebSite("食べログ", "https://tabelog.com/", "tabelog.com", CatSearch, "たべろぐ グルメ レストラン", "#D97706", "#F59E0B", "食"),
        new PopularWebSite("クックパッド", "https://cookpad.com/", "cookpad.com", CatSearch, "くっくぱっど レシピ 料理", "#EA580C", "#FB923C", "CP"),
        new PopularWebSite("ぐるなび", "https://www.gnavi.co.jp/", "gnavi.co.jp", CatSearch, "ぐるなび 飲食店 グルメ", "#B91C1C", "#EF4444", "ぐ"),
        new PopularWebSite("ホットペッパーグルメ", "https://www.hotpepper.jp/", "hotpepper.jp", CatSearch, "ほっとぺっぱー 予約 グルメ", "#DC2626", "#F87171", "HP"),
        new PopularWebSite("SUUMO", "https://suumo.jp/", "suumo.jp", CatSearch, "すーも 不動産 賃貸 住まい", "#15803D", "#22C55E", "S"),
        new PopularWebSite("livedoor", "https://www.livedoor.com/", "livedoor.com", CatSearch, "らいぶどあ ポータル ブログ", "#0369A1", "#38BDF8", "ld"),
        new PopularWebSite("goo", "https://www.goo.ne.jp/", "goo.ne.jp", CatSearch, "ぐー 辞書 ポータル", "#B91C1C", "#EF4444", "goo"),

        // --- 🤖 AI・開発 (13) ---
        new PopularWebSite("ChatGPT", "https://chatgpt.com/", "chatgpt.com", CatAiDev, "ちゃっとgpt openai ai 生成ai", "#059669", "#10B981", "AI"),
        new PopularWebSite("Google Gemini", "https://gemini.google.com/", "gemini.google.com", CatAiDev, "じぇみに google ai 生成ai", "#4F46E5", "#38BDF8", "✦"),
        new PopularWebSite("Claude", "https://claude.ai/", "claude.ai", CatAiDev, "くろーど anthropic ai 生成ai", "#B45309", "#D97706", "C"),
        new PopularWebSite("Perplexity", "https://www.perplexity.ai/", "perplexity.ai", CatAiDev, "ぱーぷれくしてぃ ai検索", "#0F766E", "#14B8A6", "P"),
        new PopularWebSite("GitHub", "https://github.com/", "github.com", CatAiDev, "ぎっとはぶ 開発 git コード", "#111827", "#374151", "GH"),
        new PopularWebSite("Qiita", "https://qiita.com/", "qiita.com", CatAiDev, "きーた 技術記事 プログラミング", "#4D7C0F", "#65A30D", "Q"),
        new PopularWebSite("Zenn", "https://zenn.dev/", "zenn.dev", CatAiDev, "ぜん 技術記事 エンジニア", "#2563EB", "#3EA8FF", "Z"),
        new PopularWebSite("Stack Overflow", "https://stackoverflow.com/", "stackoverflow.com", CatAiDev, "すたっくおーばーふろー 開発", "#EA580C", "#F97316", "SO"),
        new PopularWebSite("Figma", "https://www.figma.com/", "figma.com", CatAiDev, "ふぃぐま デザイン UI", "#7C3AED", "#EC4899", "F"),
        new PopularWebSite("Canva", "https://www.canva.com/", "canva.com", CatAiDev, "きゃんば デザイン 画像作成", "#0284C7", "#8B5CF6", "Cv"),
        new PopularWebSite("DeepL 翻訳", "https://www.deepl.com/ja/translator", "deepl.com", CatAiDev, "でぃーぷえる 翻訳 英語", "#0F2B46", "#1E40AF", "DL"),
        new PopularWebSite("Google 翻訳", "https://translate.google.co.jp/", "translate.google.co.jp", CatAiDev, "ほんやく 英語 translate", "#1D4ED8", "#60A5FA", "訳"),
        new PopularWebSite("はてなブログ", "https://hatenablog.com/", "hatenablog.com", CatAiDev, "はてな ブログ hatena", "#1E293B", "#475569", "B!"),

        // --- 💬 SNS・コミュニティ (12) ---
        new PopularWebSite("X (Twitter)", "https://x.com/", "x.com", CatSns, "ついったー えっくす twitter sns", "#09090B", "#27272A", "𝕏"),
        new PopularWebSite("Instagram", "https://www.instagram.com/", "instagram.com", CatSns, "いんすた インスタグラム 写真", "#DB2777", "#F59E0B", "IG"),
        new PopularWebSite("Facebook", "https://www.facebook.com/", "facebook.com", CatSns, "ふぇいすぶっく meta sns", "#1D4ED8", "#3B82F6", "f"),
        new PopularWebSite("TikTok", "https://www.tiktok.com/", "tiktok.com", CatSns, "てぃっくとっく ショート動画", "#09090B", "#EC4899", "♪"),
        new PopularWebSite("LINE", "https://line.me/ja/", "line.me", CatSns, "らいん メッセージ チャット", "#16A34A", "#22C55E", "LINE"),
        new PopularWebSite("Discord", "https://discord.com/app", "discord.com", CatSns, "でぃすこーど 通話 チャット", "#4F46E5", "#6366F1", "DC"),
        new PopularWebSite("Reddit", "https://www.reddit.com/", "reddit.com", CatSns, "れでぃっと 掲示板 コミュニティ", "#DC2626", "#FF4500", "r/"),
        new PopularWebSite("Threads", "https://www.threads.net/", "threads.net", CatSns, "すれっず meta sns", "#111827", "#334155", "@"),
        new PopularWebSite("Bluesky", "https://bsky.app/", "bsky.app", CatSns, "ぶるーすかい sns", "#0284C7", "#38BDF8", "BS"),
        new PopularWebSite("note", "https://note.com/", "note.com", CatSns, "のーと ブログ 記事", "#0F766E", "#2DD4BF", "n"),
        new PopularWebSite("はてなブックマーク", "https://b.hatena.ne.jp/", "b.hatena.ne.jp", CatSns, "はてぶ ブックマーク ニュース", "#0284C7", "#38BDF8", "B!"),
        new PopularWebSite("Pinterest", "https://www.pinterest.jp/", "pinterest.jp", CatSns, "ぴんたれすと 画像 アイデア", "#B91C1C", "#E11D48", "P"),

        // --- 🎬 動画・音楽・エンタメ (15) ---
        new PopularWebSite("YouTube", "https://www.youtube.com/", "youtube.com", CatMedia, "ゆーちゅーぶ 動画 配信", "#DC2626", "#FF0000", "▶"),
        new PopularWebSite("Netflix", "https://www.netflix.com/jp/", "netflix.com", CatMedia, "ねっとふりっくす 映画 ドラマ", "#111827", "#DC2626", "N"),
        new PopularWebSite("Prime Video", "https://www.amazon.co.jp/gp/video/storefront", "primevideo.com", CatMedia, "ぷらいむびでお アマプラ 映画", "#0369A1", "#00A8E1", "PV"),
        new PopularWebSite("Disney+", "https://www.disneyplus.com/ja-jp", "disneyplus.com", CatMedia, "でぃずにーぷらす 映画 アニメ", "#1E3A8A", "#2563EB", "D+"),
        new PopularWebSite("U-NEXT", "https://video.unext.jp/", "video.unext.jp", CatMedia, "ゆーねくすと 動画 映画", "#0F172A", "#0284C7", "U"),
        new PopularWebSite("TVer", "https://tver.jp/", "tver.jp", CatMedia, "てぃーばー テレビ 見逃し配信", "#0284C7", "#38BDF8", "TV"),
        new PopularWebSite("ABEMA", "https://abema.tv/", "abema.tv", CatMedia, "あべま テレビ ニュース アニメ", "#111827", "#22C55E", "AB"),
        new PopularWebSite("ニコニコ動画", "https://www.nicovideo.jp/", "nicovideo.jp", CatMedia, "にこにこ 動画 配信", "#1E293B", "#475569", "ニ"),
        new PopularWebSite("Twitch", "https://www.twitch.tv/", "twitch.tv", CatMedia, "ついっち ゲーム配信 ライブ", "#6D28D9", "#9146FF", "Tw"),
        new PopularWebSite("Spotify", "https://open.spotify.com/", "spotify.com", CatMedia, "すぽてぃふぁい 音楽 ストリーミング", "#15803D", "#1DB954", "♫"),
        new PopularWebSite("YouTube Music", "https://music.youtube.com/", "music.youtube.com", CatMedia, "ゆーちゅーぶみゅーじっく 音楽", "#B91C1C", "#FF0000", "♪"),
        new PopularWebSite("Apple Music", "https://music.apple.com/jp/", "music.apple.com", CatMedia, "あっぷるみゅーじっく 音楽", "#E11D48", "#FB7185", "♬"),
        new PopularWebSite("radiko", "https://radiko.jp/", "radiko.jp", CatMedia, "らじこ ラジオ 音声", "#0284C7", "#0EA5E9", "R"),
        new PopularWebSite("pixiv", "https://www.pixiv.net/", "pixiv.net", CatMedia, "ぴくしぶ イラスト 漫画", "#0284C7", "#0096FA", "px"),
        new PopularWebSite("少年ジャンプ+", "https://shonenjumpplus.com/", "shonenjumpplus.com", CatMedia, "じゃんぷ 漫画 コミック", "#DC2626", "#F97316", "J+"),

        // --- 🛒 ショッピング (15) ---
        new PopularWebSite("Amazon.co.jp", "https://www.amazon.co.jp/", "amazon.co.jp", CatShopping, "あまぞん 通販 ショッピング", "#1E293B", "#F59E0B", "a"),
        new PopularWebSite("楽天市場", "https://www.rakuten.co.jp/", "rakuten.co.jp", CatShopping, "らくてん 通販 ポイント", "#991B1B", "#BF0000", "R"),
        new PopularWebSite("Yahoo!ショッピング", "https://shopping.yahoo.co.jp/", "shopping.yahoo.co.jp", CatShopping, "やふーしょっぴんぐ 通販", "#EA580C", "#FB923C", "Y!"),
        new PopularWebSite("メルカリ", "https://jp.mercari.com/", "mercari.com", CatShopping, "めるかり フリマ 中古", "#DC2626", "#FF0211", "m"),
        new PopularWebSite("ZOZOTOWN", "https://zozo.jp/", "zozo.jp", CatShopping, "ぞぞたうん ファッション 服", "#09090B", "#3F3F46", "ZO"),
        new PopularWebSite("ヨドバシ.com", "https://www.yodobashi.com/", "yodobashi.com", CatShopping, "よどばし 家電 通販", "#111827", "#DC2626", "ヨ"),
        new PopularWebSite("ビックカメラ.com", "https://www.biccamera.com/", "biccamera.com", CatShopping, "びっくかめら 家電 通販", "#B91C1C", "#EF4444", "B"),
        new PopularWebSite("UNIQLO", "https://www.uniqlo.com/jp/ja/", "uniqlo.com", CatShopping, "ゆにくろ 服 ファッション", "#DC2626", "#EF4444", "UQ"),
        new PopularWebSite("無印良品", "https://www.muji.com/jp/ja/store", "muji.com", CatShopping, "むじるし 雑貨 インテリア", "#7F1D1D", "#991B1B", "無"),
        new PopularWebSite("ニトリネット", "https://www.nitori-net.jp/", "nitori-net.jp", CatShopping, "にとり 家具 インテリア", "#0F766E", "#14B8A6", "ニ"),
        new PopularWebSite("モノタロウ", "https://www.monotaro.com/", "monotaro.com", CatShopping, "ものたろう 工具 資材", "#B91C1C", "#DC2626", "M"),
        new PopularWebSite("アスクル", "https://www.askul.co.jp/", "askul.co.jp", CatShopping, "あすくる 事務用品 オフィス", "#DC2626", "#F97316", "A"),
        new PopularWebSite("DMM.com", "https://www.dmm.com/", "dmm.com", CatShopping, "でぃーえむえむ 動画 電子書籍", "#0F172A", "#334155", "DMM"),
        new PopularWebSite("楽天ブックス", "https://books.rakuten.co.jp/", "books.rakuten.co.jp", CatShopping, "らくてんぶっくす 本 書籍", "#991B1B", "#DC2626", "本"),
        new PopularWebSite("Qoo10", "https://www.qoo10.jp/", "qoo10.jp", CatShopping, "きゅーてん 通販 コスメ", "#E11D48", "#FB7185", "Q10"),

        // --- 💼 仕事・クラウド (15) ---
        new PopularWebSite("Gmail", "https://mail.google.com/", "mail.google.com", CatWork, "じーめーる メール google", "#DC2626", "#EA4335", "M"),
        new PopularWebSite("Google ドライブ", "https://drive.google.com/", "drive.google.com", CatWork, "どらいぶ クラウド ファイル", "#1D4ED8", "#22C55E", "▲"),
        new PopularWebSite("Google カレンダー", "https://calendar.google.com/", "calendar.google.com", CatWork, "かれんだー 予定 スケジュール", "#2563EB", "#60A5FA", "31"),
        new PopularWebSite("Google マップ", "https://maps.google.co.jp/", "maps.google.co.jp", CatWork, "まっぷ 地図 ルート 乗換", "#16A34A", "#3B82F6", "◎"),
        new PopularWebSite("Google フォト", "https://photos.google.com/", "photos.google.com", CatWork, "ふぉと 写真 アルバム", "#EA580C", "#FACC15", "✿"),
        new PopularWebSite("Google ドキュメント", "https://docs.google.com/", "docs.google.com", CatWork, "どきゅめんと 文書 ワード", "#2563EB", "#3B82F6", "≡"),
        new PopularWebSite("Google スプレッドシート", "https://sheets.google.com/", "sheets.google.com", CatWork, "すぷれっどしーと 表計算 エクセル", "#15803D", "#22C55E", "⊞"),
        new PopularWebSite("Outlook.com", "https://outlook.live.com/", "outlook.live.com", CatWork, "あうとするっく メール microsoft", "#0369A1", "#0078D4", "O"),
        new PopularWebSite("OneDrive", "https://onedrive.live.com/", "onedrive.live.com", CatWork, "わんどらいぶ クラウド microsoft", "#0284C7", "#38BDF8", "☁"),
        new PopularWebSite("Microsoft 365", "https://www.office.com/", "office.com", CatWork, "おふぃす excel word powerpoint", "#C2410C", "#EA580C", "365"),
        new PopularWebSite("iCloud", "https://www.icloud.com/", "icloud.com", CatWork, "あいくらうど apple クラウド", "#0284C7", "#60A5FA", "☁"),
        new PopularWebSite("Dropbox", "https://www.dropbox.com/", "dropbox.com", CatWork, "どろっぷぼっくす クラウド 共有", "#1D4ED8", "#0061FF", "❖"),
        new PopularWebSite("Notion", "https://www.notion.so/", "notion.so", CatWork, "のーしょん メモ ドキュメント", "#111827", "#374151", "N"),
        new PopularWebSite("Slack", "https://app.slack.com/", "slack.com", CatWork, "すらっく チャット ビジネス", "#4A154B", "#7C3AED", "#"),
        new PopularWebSite("Chatwork", "https://www.chatwork.com/", "chatwork.com", CatWork, "ちゃっとわーく ビジネス チャット", "#DC2626", "#EF4444", "CW"),

        // --- 📰 ニュース・天気・交通 (13) ---
        new PopularWebSite("Yahoo!ニュース", "https://news.yahoo.co.jp/", "news.yahoo.co.jp", CatNews, "やふーにゅーす 速報 時事", "#B91C1C", "#EF4444", "Y新"),
        new PopularWebSite("NHK ニュース", "https://www3.nhk.or.jp/news/", "nhk.or.jp", CatNews, "えぬえいちけー ニュース 速報", "#1E3A8A", "#2563EB", "NHK"),
        new PopularWebSite("日本経済新聞", "https://www.nikkei.com/", "nikkei.com", CatNews, "にっけい 経済 ニュース 株価", "#0F172A", "#1E3A8A", "日経"),
        new PopularWebSite("朝日新聞デジタル", "https://www.asahi.com/", "asahi.com", CatNews, "あさひ 新聞 ニュース", "#1E40AF", "#3B82F6", "朝"),
        new PopularWebSite("読売新聞オンライン", "https://www.yomiuri.co.jp/", "yomiuri.co.jp", CatNews, "よみうり 新聞 ニュース", "#1E293B", "#475569", "読"),
        new PopularWebSite("ITmedia", "https://www.itmedia.co.jp/", "itmedia.co.jp", CatNews, "あいてぃーめでぃあ IT テクノロジー", "#B91C1C", "#DC2626", "IT"),
        new PopularWebSite("GIGAZINE", "https://gigazine.net/", "gigazine.net", CatNews, "ぎがじん ニュース IT ガジェット", "#0F172A", "#334155", "GZ"),
        new PopularWebSite("Impress Watch", "https://www.watch.impress.co.jp/", "watch.impress.co.jp", CatNews, "いんぷれす PC 家電 ニュース", "#1D4ED8", "#0EA5E9", "IW"),
        new PopularWebSite("ウェザーニュース", "https://weathernews.jp/", "weathernews.jp", CatNews, "うぇざー 天気予報 雨雲レーダー", "#0284C7", "#38BDF8", "☀"),
        new PopularWebSite("tenki.jp", "https://tenki.jp/", "tenki.jp", CatNews, "てんき 天気予報 気象協会", "#EA580C", "#F59E0B", "天"),
        new PopularWebSite("Yahoo!路線情報", "https://transit.yahoo.co.jp/", "transit.yahoo.co.jp", CatNews, "ろせん 乗換案内 電車", "#0369A1", "#0EA5E9", "乗"),
        new PopularWebSite("じゃらんnet", "https://www.jalan.net/", "jalan.net", CatNews, "じゃらん 旅行 ホテル 宿泊", "#EA580C", "#FB923C", "旅"),
        new PopularWebSite("楽天トラベル", "https://travel.rakuten.co.jp/", "travel.rakuten.co.jp", CatNews, "らくてんとらべる 旅行 ホテル", "#15803D", "#22C55E", "宿"),

        // --- 🏦 金融・配送・行政 (13) ---
        new PopularWebSite("三井住友銀行", "https://www.smbc.co.jp/", "smbc.co.jp", CatLifeFinance, "みついすみとも 銀行 SMBC ネットバンキング", "#14532D", "#16A34A", "SM"),
        new PopularWebSite("三菱UFJ銀行", "https://www.bk.mufg.jp/", "bk.mufg.jp", CatLifeFinance, "みつびし 銀行 MUFG ネットバンキング", "#991B1B", "#DC2626", "UFJ"),
        new PopularWebSite("みずほ銀行", "https://www.mizuhobank.co.jp/", "mizuhobank.co.jp", CatLifeFinance, "みずほ 銀行 ネットバンキング", "#1E3A8A", "#2563EB", "み"),
        new PopularWebSite("楽天銀行", "https://www.rakuten-bank.co.jp/", "rakuten-bank.co.jp", CatLifeFinance, "らくてんぎんこう 銀行", "#1D4ED8", "#BF0000", "R銀"),
        new PopularWebSite("住信SBIネット銀行", "https://www.netbk.co.jp/", "netbk.co.jp", CatLifeFinance, "すみしん SBI 銀行", "#0369A1", "#0EA5E9", "SBI"),
        new PopularWebSite("ゆうちょダイレクト", "https://www.jp-bank.japanpost.jp/", "jp-bank.japanpost.jp", CatLifeFinance, "ゆうちょ 銀行 郵便局", "#15803D", "#22C55E", "〒"),
        new PopularWebSite("PayPay", "https://paypay.ne.jp/", "paypay.ne.jp", CatLifeFinance, "ぺいぺい 決済 キャッシュレス", "#DC2626", "#FF0033", "P"),
        new PopularWebSite("楽天証券", "https://www.rakuten-sec.co.jp/", "rakuten-sec.co.jp", CatLifeFinance, "らくてんしょうけん 株 NISA 投資", "#991B1B", "#DC2626", "R証"),
        new PopularWebSite("SBI証券", "https://www.sbisec.co.jp/", "sbisec.co.jp", CatLifeFinance, "えすびーあい 株 NISA 投資", "#1E3A8A", "#3B82F6", "証"),
        new PopularWebSite("マネーフォワード ME", "https://moneyforward.com/", "moneyforward.com", CatLifeFinance, "まねーふぉわーど 家計簿 資産管理", "#EA580C", "#F97316", "MF"),
        new PopularWebSite("ヤマト運輸", "https://www.kuronekoyamato.co.jp/", "kuronekoyamato.co.jp", CatLifeFinance, "くろねこ 宅急便 荷物追跡 配送", "#111827", "#FACC15", "猫"),
        new PopularWebSite("日本郵便", "https://www.post.japanpost.jp/", "post.japanpost.jp", CatLifeFinance, "ゆうびん ゆうパック 追跡", "#B91C1C", "#EF4444", "〒"),
        new PopularWebSite("マイナポータル", "https://myna.go.jp/", "myna.go.jp", CatLifeFinance, "まいなぽーたる マイナンバー 行政 e-Tax", "#0369A1", "#38BDF8", "マ")
    };

    /// <summary>
    /// 渡された URL のホスト名から、日本 TOP 100 定番サイトに該当するものを自動検索します。
    /// サブドメイン（www. / m. / jp. 等）にも柔軟にマッチします。
    /// </summary>
    public static PopularWebSite? FindByUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            return null;
        }

        string host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        // 1. ホスト完全一致（例: mail.google.com, news.yahoo.co.jp）
        PopularWebSite? exact = AllSites.FirstOrDefault(s =>
            s.Domain.Equals(host, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        // 2. twitter.com -> X (Twitter)、google.com -> Google 等の代表的な別名ドメイン
        if (host.Equals("twitter.com", StringComparison.Ordinal) || host.EndsWith(".twitter.com", StringComparison.Ordinal))
        {
            return AllSites.FirstOrDefault(s => s.Domain == "x.com");
        }
        if (host.Equals("google.com", StringComparison.Ordinal))
        {
            return AllSites.FirstOrDefault(s => s.Domain == "google.co.jp");
        }
        if (host.Equals("youtu.be", StringComparison.Ordinal))
        {
            return AllSites.FirstOrDefault(s => s.Domain == "youtube.com");
        }

        // 3. サブドメイン後方一致（より長いドメイン定義を優先して誤爆を防ぐ）
        return AllSites
            .Where(s => host.EndsWith("." + s.Domain, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Domain.Length)
            .FirstOrDefault();
    }

    /// <summary>
    /// 4.5倍拡大しても一切ぼやけない高解像度ベクター（DrawingImage）ブランドアイコンを生成してキャッシュします。
    /// </summary>
    public static ImageSource CreateBrandIcon(PopularWebSite site)
    {
        if (BrandIconCache.TryGetValue(site.Domain, out ImageSource? cached))
        {
            return cached;
        }

        var group = new DrawingGroup();

        Color primary = (Color)ColorConverter.ConvertFromString(site.PrimaryHex);
        Color secondary = (Color)ColorConverter.ConvertFromString(site.SecondaryHex);
        Color fgColor = (Color)ColorConverter.ConvertFromString(site.ForegroundHex);

        // 背景グラデーション角丸スクワークル（macOS アイコン風）
        var bgBrush = new LinearGradientBrush(secondary, primary, 45.0);
        group.Children.Add(new GeometryDrawing(
            bgBrush,
            new Pen(new SolidColorBrush(Color.FromArgb(105, 255, 255, 255)), 1.5),
            new RectangleGeometry(new Rect(4, 4, 56, 56), 15, 15)));

        // 上部の繊細なガラス光沢ハイライト
        var glossBrush = new LinearGradientBrush(
            Color.FromArgb(85, 255, 255, 255),
            Color.FromArgb(0, 255, 255, 255),
            90.0);
        group.Children.Add(new GeometryDrawing(
            glossBrush,
            null,
            new RectangleGeometry(new Rect(6, 6, 52, 26), 13, 13)));

        // 文字数に応じた最適なフォントサイズでくっきり中央描画
        double fontSize = site.Glyph.Length switch
        {
            1 => 30.0,
            2 => 22.0,
            3 => 16.5,
            _ => 13.5
        };

        var formatted = new FormattedText(
            site.Glyph,
            System.Globalization.CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI, Yu Gothic UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            fontSize,
            new SolidColorBrush(fgColor),
            1.0);

        double tx = (64.0 - formatted.Width) / 2.0;
        double ty = (64.0 - formatted.Height) / 2.0;
        Geometry textGeo = formatted.BuildGeometry(new Point(tx, ty));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(fgColor), null, textGeo));

        var img = new DrawingImage(group);
        img.Freeze();
        BrandIconCache[site.Domain] = img;
        return img;
    }
}
