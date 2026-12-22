using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace EnvanterSayimApp
{
    // =========================================================================
    // DATA MODELS (SERIAL TABLE: NO | SERIAL NO | STATUS)
    // =========================================================================
    [Serializable]
    public class SerialRecord
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string SerialNo { get; set; } = "";
        public string Status { get; set; } = "";
    }

    [Serializable]
    public class ProductItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string PhotoBase64 { get; set; }
    }

    [Serializable]
    public class RoomProductEntry
    {
        public string ProductId { get; set; }
        public string ProductName { get; set; } = "";
        public int Quantity { get; set; }
        public List<SerialRecord> Serials { get; set; } = new List<SerialRecord>();
    }

    [Serializable]
    public class InventoryPage
    {
        public string Id { get; set; } = "page_" + Guid.NewGuid().ToString("N").Substring(0, 10);
        public string Name { get; set; } = "";
        public string MonthKey { get; set; } = ""; // Örn: "2026-11" (Otomatik aylık sayfalar için), manuel özel sayfalarda boş
        public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss");
        public List<RoomData> Rooms { get; set; } = new List<RoomData>();
    }

    public class ComparisonRow
    {
        public string ProductKey { get; set; } = "";
        public string ProductId { get; set; } = "";
        public string ProductName { get; set; } = "";
        public int Qty1 { get; set; }
        public int Qty2 { get; set; }
        public int Diff => Qty2 - Qty1;
        public string StatusCode { get; set; } = "same"; // "new" | "increase" | "decrease" | "same"
    }

    [Serializable]
    public class RoomData
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Note { get; set; }
        public List<RoomProductEntry> Items { get; set; } = new List<RoomProductEntry>();

        public int GetQuantity(string productId)
        {
            var entry = Items.FirstOrDefault(x => x.ProductId == productId);
            return entry != null ? entry.Quantity : 0;
        }

        public List<SerialRecord> GetSerials(string productId)
        {
            var entry = Items.FirstOrDefault(x => x.ProductId == productId);
            if (entry == null) return new List<SerialRecord>();
            if (entry.Serials == null) entry.Serials = new List<SerialRecord>();
            return entry.Serials;
        }

        public bool HasProduct(string productId)
        {
            return Items.Any(x => x.ProductId == productId);
        }

        public void SetQuantity(string productId, int qty)
        {
            if (qty < 0) qty = 0;
            var entry = Items.FirstOrDefault(x => x.ProductId == productId);
            if (entry != null)
            {
                entry.Quantity = qty;
            }
            else
            {
                Items.Add(new RoomProductEntry { ProductId = productId, Quantity = qty });
            }
        }

        public void RemoveProduct(string productId)
        {
            Items.RemoveAll(x => x.ProductId == productId);
        }
    }

    [Serializable]
    public class InventoryStore
    {
        public string ViewMode { get; set; } = "list"; // "list" | "grid"
        public bool DarkMode { get; set; } = true;     // Dark / Light Mode
        public string Language { get; set; } = "tr";   // "tr" | "en"
        public int ColorTheme { get; set; } = 0;       // 0: Siyah & Beyaz, 1: Siyah & Altın, 2: Siyah & Kırmızı, 3: Gece Mavisi & Turkuaz
        public string ActiveInventoryType { get; set; } = "general"; // "general" | "laptop"
        public bool LaptopSeparated { get; set; } = false;

        // 1) GENEL ENVANTER (Laptop hariç tüm ekipmanlar)
        public string ActivePageId { get; set; } = "";
        public List<ProductItem> Products { get; set; } = new List<ProductItem>();
        public List<RoomData> Rooms { get; set; } = new List<RoomData>();
        public List<InventoryPage> Pages { get; set; } = new List<InventoryPage>();

        // 2) LAPTOP ENVANTERİ (Tamamen ayrı odalar, laptop modelleri, seri nolar ve aylık sayfalar)
        public string LaptopActivePageId { get; set; } = "";
        public List<ProductItem> LaptopProducts { get; set; } = new List<ProductItem>();
        public List<RoomData> LaptopRooms { get; set; } = new List<RoomData>();
        public List<InventoryPage> LaptopPages { get; set; } = new List<InventoryPage>();

        [XmlIgnore]
        public bool IsLaptopMode => string.Equals(ActiveInventoryType, "laptop", StringComparison.OrdinalIgnoreCase);

        [XmlIgnore]
        public List<ProductItem> CurrentProducts
        {
            get => IsLaptopMode ? LaptopProducts : Products;
            set { if (IsLaptopMode) LaptopProducts = value ?? new List<ProductItem>(); else Products = value ?? new List<ProductItem>(); }
        }

        [XmlIgnore]
        public List<RoomData> CurrentRooms
        {
            get => IsLaptopMode ? LaptopRooms : Rooms;
            set { if (IsLaptopMode) LaptopRooms = value ?? new List<RoomData>(); else Rooms = value ?? new List<RoomData>(); }
        }

        [XmlIgnore]
        public List<InventoryPage> CurrentPages
        {
            get => IsLaptopMode ? LaptopPages : Pages;
            set { if (IsLaptopMode) LaptopPages = value ?? new List<InventoryPage>(); else Pages = value ?? new List<InventoryPage>(); }
        }

        [XmlIgnore]
        public string CurrentActivePageId
        {
            get => IsLaptopMode ? LaptopActivePageId : ActivePageId;
            set { if (IsLaptopMode) LaptopActivePageId = value ?? ""; else ActivePageId = value ?? ""; }
        }
    }

    public class SmoothFlowPanel : FlowLayoutPanel
    {
        public SmoothFlowPanel()
        {
            this.DoubleBuffered = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }
    }

    // =========================================================================
    // HELPER: IMAGE, FULL TR/EN LOCALIZATION, 4 SLEEK THEMES & STORAGE
    // =========================================================================
    public static class AppHelper
    {
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplyWindowTitleBarTheme(Form form, bool isDark)
        {
            try
            {
                int useDark = isDark ? 1 : 0;
                DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int));
                DwmSetWindowAttribute(form.Handle, 19, ref useDark, sizeof(int));
            }
            catch { }
        }

        public static bool IsLaptopProduct(string productName)
        {
            if (string.IsNullOrWhiteSpace(productName)) return false;
            return productName.IndexOf("laptop", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // İngilizce arayüzde kayıtlı varsayılan Türkçe açıklamaları ve terimleri de temiz İngilizce göster
        public static string LocalizeText(string raw, bool isEn)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            if (!isEn) return raw;

            string val = raw;
            if (val.Equals("Ana Envanter Odası", StringComparison.OrdinalIgnoreCase))
                return "Main Inventory Room";
            if (val.Equals("Laptop Envanter Odası", StringComparison.OrdinalIgnoreCase))
                return "Laptop Inventory Room";
            if (val.Equals("Aktif", StringComparison.OrdinalIgnoreCase))
                return "Active";
            if (val.Equals("Depoda", StringComparison.OrdinalIgnoreCase))
                return "In Stock";
            if (val.Equals("Arızalı", StringComparison.OrdinalIgnoreCase))
                return "Broken";
            if (val.Equals("Zimmetli", StringComparison.OrdinalIgnoreCase))
                return "Assigned";

            // Standart ürün adlarındaki Türkçe kelimeleri İngilizce modda akıllıca çevir
            val = ReplaceCaseInsensitive(val, "kablosuz klavye", "wireless keyboard");
            val = ReplaceCaseInsensitive(val, "kablolu klavye", "wired keyboard");
            val = ReplaceCaseInsensitive(val, "kablosuz mouse", "wireless mouse");
            val = ReplaceCaseInsensitive(val, "kablolu mouse", "wired mouse");
            val = ReplaceCaseInsensitive(val, "kulaklık", "headset");
            val = ReplaceCaseInsensitive(val, "klavye", "keyboard");
            return val;
        }

        private static string ReplaceCaseInsensitive(string input, string search, string replacement)
        {
            int idx = input.IndexOf(search, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return input;
            return input.Substring(0, idx) + replacement + input.Substring(idx + search.Length);
        }

        // =====================================================================
        // 4 ŞIK İKİLİ RENK PALETİ (SİYAH AĞIRLIKLI MODERN TEMALAR)
        // 0: Saf Siyah & Beyaz (Mat Karbon)
        // 1: Siyah & Altın
        // 2: Siyah & Kırmızı
        // 3: Gece Mavisi & Turkuaz
        // =====================================================================
        public static Color GetPrimaryColor(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(234, 179, 8) : Color.FromArgb(180, 83, 9);       // Siyah & Altın
                case 2: return dark ? Color.FromArgb(220, 38, 38) : Color.FromArgb(185, 28, 28);      // Siyah & Kırmızı
                case 3: return dark ? Color.FromArgb(14, 165, 233) : Color.FromArgb(2, 132, 199);     // Gece Mavisi & Turkuaz
                default: return dark ? Color.FromArgb(244, 244, 245) : Color.FromArgb(24, 24, 27);    // Saf Siyah & Beyaz
            }
        }

        public static Color GetPrimaryForeColor(int themeIdx, bool dark)
        {
            if (themeIdx == 0 && dark) return Color.FromArgb(9, 9, 11);      // Beyaz buton üstünde siyah yazı
            if (themeIdx == 1 && dark) return Color.FromArgb(15, 15, 12);    // Altın buton üstünde siyah yazı
            return Color.White;
        }

        public static Color GetSecondaryColor(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(245, 158, 11) : Color.FromArgb(41, 37, 36);      // Amber / Koyu Kömür
                case 2: return dark ? Color.FromArgb(248, 113, 113) : Color.FromArgb(30, 41, 59);     // Kırmızı Ton / Koyu Gri
                case 3: return dark ? Color.FromArgb(20, 184, 166) : Color.FromArgb(13, 148, 136);    // Turkuaz
                default: return dark ? Color.FromArgb(161, 161, 170) : Color.FromArgb(82, 82, 91);    // Gümüş / Koyu Gri
            }
        }

        public static Color GetSecondaryForeColor(int themeIdx, bool dark)
        {
            if (themeIdx == 0 && dark) return Color.FromArgb(9, 9, 11);
            if (themeIdx == 1 && dark) return Color.FromArgb(15, 15, 12);
            return Color.White;
        }

        public static Color GetPrimarySoftBg(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(52, 41, 16) : Color.FromArgb(254, 243, 199);
                case 2: return dark ? Color.FromArgb(66, 20, 24) : Color.FromArgb(254, 226, 226);
                case 3: return dark ? Color.FromArgb(15, 58, 92) : Color.FromArgb(224, 242, 254);
                default: return dark ? Color.FromArgb(39, 39, 44) : Color.FromArgb(228, 228, 231);
            }
        }

        public static Color GetSecondarySoftBg(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(64, 45, 14) : Color.FromArgb(254, 243, 199);
                case 2: return dark ? Color.FromArgb(66, 24, 28) : Color.FromArgb(254, 226, 226);
                case 3: return dark ? Color.FromArgb(19, 78, 74) : Color.FromArgb(204, 251, 241);
                default: return dark ? Color.FromArgb(34, 34, 40) : Color.FromArgb(244, 244, 245);
            }
        }

        public static Color GetBgColor(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(9, 9, 8) : Color.FromArgb(250, 250, 249);        // Mat Siyah / Kırık Beyaz
                case 2: return dark ? Color.FromArgb(10, 8, 9) : Color.FromArgb(248, 250, 252);       // Obsidyen Siyah / Açık Gri
                case 3: return dark ? Color.FromArgb(9, 14, 26) : Color.FromArgb(241, 245, 249);      // Gece Mavisi / Açık Buz
                default: return dark ? Color.FromArgb(8, 8, 10) : Color.FromArgb(244, 244, 245);      // Saf Siyah / Temiz Beyaz-Gri
            }
        }

        public static Color GetCardColor(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(20, 19, 16) : Color.White;                       // Koyu Karbon
                case 2: return dark ? Color.FromArgb(22, 16, 18) : Color.White;                       // Koyu Obsidyen
                case 3: return dark ? Color.FromArgb(17, 25, 44) : Color.White;                       // Koyu Lacivert
                default: return dark ? Color.FromArgb(18, 18, 21) : Color.White;                      // Mat Karbon Siyah
            }
        }

        public static Color GetSurfaceAltColor(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(36, 33, 27) : Color.FromArgb(245, 245, 244);
                case 2: return dark ? Color.FromArgb(38, 26, 30) : Color.FromArgb(241, 245, 249);
                case 3: return dark ? Color.FromArgb(28, 41, 68) : Color.FromArgb(226, 232, 240);
                default: return dark ? Color.FromArgb(30, 30, 36) : Color.FromArgb(228, 228, 231);
            }
        }

        public static Color GetInputBgColor(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(12, 12, 10) : Color.White;
                case 2: return dark ? Color.FromArgb(14, 10, 11) : Color.White;
                case 3: return dark ? Color.FromArgb(12, 18, 33) : Color.White;
                default: return dark ? Color.FromArgb(11, 11, 13) : Color.White;
            }
        }

        public static Color GetBorderColor(int themeIdx, bool dark)
        {
            switch (themeIdx)
            {
                case 1: return dark ? Color.FromArgb(62, 54, 36) : Color.FromArgb(214, 211, 209);
                case 2: return dark ? Color.FromArgb(68, 38, 46) : Color.FromArgb(203, 213, 225);
                case 3: return dark ? Color.FromArgb(44, 64, 102) : Color.FromArgb(203, 213, 225);
                default: return dark ? Color.FromArgb(44, 44, 52) : Color.FromArgb(212, 212, 216);
            }
        }

        private static readonly Dictionary<string, Image> ImageCache = new Dictionary<string, Image>();

        public static string DataFilePath
        {
            get
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(dir, "envanter_verisi.xml");
            }
        }

        public static void ClearImageCache(string productId = null)
        {
            if (productId == null)
            {
                foreach (var img in ImageCache.Values) img.Dispose();
                ImageCache.Clear();
            }
            else if (ImageCache.ContainsKey(productId))
            {
                ImageCache[productId].Dispose();
                ImageCache.Remove(productId);
            }
        }

        public static Image GetProductImage(ProductItem product)
        {
            if (product == null || string.IsNullOrEmpty(product.PhotoBase64))
                return null;

            if (ImageCache.TryGetValue(product.Id, out Image cached))
                return cached;

            try
            {
                byte[] bytes = Convert.FromBase64String(product.PhotoBase64);
                using (var ms = new MemoryStream(bytes))
                {
                    Image loaded = Image.FromStream(ms);
                    Bitmap clone = new Bitmap(loaded);
                    loaded.Dispose();
                    ImageCache[product.Id] = clone;
                    return clone;
                }
            }
            catch
            {
                return null;
            }
        }

        public static string LoadAndResizeImageToBase64(string filePath, int maxSize = 400)
        {
            using (Image src = Image.FromFile(filePath))
            {
                int w = src.Width;
                int h = src.Height;
                if (w > h && w > maxSize)
                {
                    h = (int)Math.Round((double)h * maxSize / w);
                    w = maxSize;
                }
                else if (h >= w && h > maxSize)
                {
                    w = (int)Math.Round((double)w * maxSize / h);
                    h = maxSize;
                }

                using (Bitmap bmp = new Bitmap(w, h))
                {
                    using (Graphics g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White);
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.SmoothingMode = SmoothingMode.HighQuality;
                        g.DrawImage(src, 0, 0, w, h);
                    }
                    using (MemoryStream ms = new MemoryStream())
                    {
                        bmp.Save(ms, ImageFormat.Jpeg);
                        return Convert.ToBase64String(ms.ToArray());
                    }
                }
            }
        }

        private static readonly string[] TrMonths = new[]
        {
            "Ocak", "Şubat", "Mart", "Nisan", "Mayıs", "Haziran",
            "Temmuz", "Ağustos", "Eylül", "Ekim", "Kasım", "Aralık"
        };

        private static readonly string[] EnMonths = new[]
        {
            "January", "February", "March", "April", "May", "June",
            "July", "August", "September", "October", "November", "December"
        };

        public static string GetDefaultMonthlyPageName(DateTime dt, bool isEn, bool isLaptop = false)
        {
            int idx = Math.Max(0, Math.Min(11, dt.Month - 1));
            if (isLaptop)
                return isEn ? $"{EnMonths[idx]} {dt.Year} Laptop Inventory" : $"{TrMonths[idx]} {dt.Year} Laptop Envanteri";
            return isEn ? $"{EnMonths[idx]} {dt.Year} Inventory" : $"{TrMonths[idx]} {dt.Year} Envanteri";
        }

        public static string GetPageDisplayName(InventoryPage page, bool isEn, bool isLaptop = false)
        {
            if (page == null) return "";
            if (!string.IsNullOrEmpty(page.MonthKey) && page.MonthKey.Length == 7 && page.MonthKey[4] == '-')
            {
                if (int.TryParse(page.MonthKey.Substring(0, 4), out int y) &&
                    int.TryParse(page.MonthKey.Substring(5, 2), out int m) &&
                    m >= 1 && m <= 12)
                {
                    if (isLaptop)
                    {
                        string autoLapTr = $"{TrMonths[m - 1]} {y} Laptop Envanteri";
                        string autoLapEn = $"{EnMonths[m - 1]} {y} Laptop Inventory";
                        if (string.IsNullOrWhiteSpace(page.Name) ||
                            page.Name.Equals(autoLapTr, StringComparison.OrdinalIgnoreCase) ||
                            page.Name.Equals(autoLapEn, StringComparison.OrdinalIgnoreCase))
                        {
                            return isEn ? autoLapEn : autoLapTr;
                        }
                    }
                    else
                    {
                        string autoTr = $"{TrMonths[m - 1]} {y} Envanteri";
                        string autoEn = $"{EnMonths[m - 1]} {y} Inventory";
                        if (string.IsNullOrWhiteSpace(page.Name) ||
                            page.Name.Equals(autoTr, StringComparison.OrdinalIgnoreCase) ||
                            page.Name.Equals(autoEn, StringComparison.OrdinalIgnoreCase))
                        {
                            return isEn ? autoEn : autoTr;
                        }
                    }
                }
            }
            return page.Name ?? "";
        }

        public static List<RoomData> CloneRooms(List<RoomData> source, bool zeroQuantities = false)
        {
            var list = new List<RoomData>();
            if (source == null) return list;
            foreach (var r in source)
            {
                var clonedRoom = new RoomData
                {
                    Id = r.Id,
                    Name = r.Name,
                    Note = r.Note,
                    Items = new List<RoomProductEntry>()
                };
                if (r.Items != null)
                {
                    foreach (var it in r.Items)
                    {
                        var clonedEntry = new RoomProductEntry
                        {
                            ProductId = it.ProductId,
                            ProductName = it.ProductName ?? "",
                            Quantity = zeroQuantities ? 0 : it.Quantity,
                            Serials = new List<SerialRecord>()
                        };
                        if (!zeroQuantities && it.Serials != null)
                        {
                            foreach (var sr in it.Serials)
                            {
                                clonedEntry.Serials.Add(new SerialRecord
                                {
                                    Id = sr.Id,
                                    SerialNo = sr.SerialNo,
                                    Status = sr.Status
                                });
                            }
                        }
                        clonedRoom.Items.Add(clonedEntry);
                    }
                }
                list.Add(clonedRoom);
            }
            return list;
        }

        private static void SyncProductNameSnapshotsForSection(List<ProductItem> products, List<RoomData> rooms, List<InventoryPage> pages)
        {
            if (products == null) return;
            var nameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in products)
            {
                if (!string.IsNullOrEmpty(p.Id)) nameMap[p.Id] = p.Name ?? "";
            }

            Action<List<RoomData>> fillRooms = list =>
            {
                if (list == null) return;
                foreach (var r in list)
                {
                    if (r.Items == null) continue;
                    foreach (var it in r.Items)
                    {
                        if (!string.IsNullOrEmpty(it.ProductId) && nameMap.TryGetValue(it.ProductId, out string nm))
                            it.ProductName = nm;
                    }
                }
            };

            fillRooms(rooms);
            if (pages != null)
            {
                foreach (var pg in pages)
                    fillRooms(pg.Rooms);
            }
        }

        public static void SyncProductNameSnapshots(InventoryStore store)
        {
            if (store == null) return;
            SyncProductNameSnapshotsForSection(store.Products, store.Rooms, store.Pages);
            SyncProductNameSnapshotsForSection(store.LaptopProducts, store.LaptopRooms, store.LaptopPages);
        }

        public static void SyncActivePageRooms(InventoryStore store)
        {
            if (store == null) return;
            if (store.Pages == null) store.Pages = new List<InventoryPage>();
            if (store.Rooms == null) store.Rooms = new List<RoomData>();
            if (store.LaptopPages == null) store.LaptopPages = new List<InventoryPage>();
            if (store.LaptopRooms == null) store.LaptopRooms = new List<RoomData>();

            var activeGen = store.Pages.FirstOrDefault(p => p.Id == store.ActivePageId);
            if (activeGen != null) activeGen.Rooms = store.Rooms;

            var activeLap = store.LaptopPages.FirstOrDefault(p => p.Id == store.LaptopActivePageId);
            if (activeLap != null) activeLap.Rooms = store.LaptopRooms;

            SyncProductNameSnapshots(store);
        }

        private static List<RoomData> ExtractLaptopRoomsInPlace(List<RoomData> generalRooms, HashSet<string> laptopIds)
        {
            var lapRooms = new List<RoomData>();
            if (generalRooms == null) return lapRooms;

            foreach (var room in generalRooms)
            {
                if (room.Items == null) room.Items = new List<RoomProductEntry>();
                var lapEntries = room.Items.Where(it =>
                    (!string.IsNullOrEmpty(it.ProductId) && laptopIds.Contains(it.ProductId)) ||
                    IsLaptopProduct(it.ProductName) ||
                    (it.Serials != null && it.Serials.Count > 0)
                ).ToList();

                if (lapEntries.Count > 0 || string.Equals(room.Name, "inventory", StringComparison.OrdinalIgnoreCase))
                {
                    var clonedLap = new RoomData
                    {
                        Id = "lr_" + (room.Id ?? Guid.NewGuid().ToString("N").Substring(0, 8)),
                        Name = room.Name,
                        Note = string.Equals(room.Note, "Ana Envanter Odası", StringComparison.OrdinalIgnoreCase)
                            ? "Laptop Envanter Odası"
                            : room.Note,
                        Items = new List<RoomProductEntry>()
                    };
                    foreach (var it in lapEntries)
                    {
                        var clonedEntry = new RoomProductEntry
                        {
                            ProductId = it.ProductId,
                            ProductName = it.ProductName ?? "",
                            Quantity = it.Quantity,
                            Serials = new List<SerialRecord>()
                        };
                        if (it.Serials != null)
                        {
                            foreach (var sr in it.Serials)
                            {
                                clonedEntry.Serials.Add(new SerialRecord
                                {
                                    Id = sr.Id,
                                    SerialNo = sr.SerialNo,
                                    Status = sr.Status
                                });
                            }
                        }
                        clonedLap.Items.Add(clonedEntry);
                    }
                    lapRooms.Add(clonedLap);
                }

                // Genel envanter odasından laptop kayıtlarını tamamen kaldır
                if (lapEntries.Count > 0)
                {
                    var removeSet = new HashSet<RoomProductEntry>(lapEntries);
                    room.Items.RemoveAll(it => removeSet.Contains(it));
                }
            }

            return lapRooms;
        }

        private static string ConvertPageNameToLaptopName(InventoryPage pg)
        {
            if (pg == null) return "";
            if (!string.IsNullOrEmpty(pg.MonthKey) && pg.MonthKey.Length == 7 && pg.MonthKey[4] == '-')
            {
                if (int.TryParse(pg.MonthKey.Substring(0, 4), out int y) &&
                    int.TryParse(pg.MonthKey.Substring(5, 2), out int m) &&
                    m >= 1 && m <= 12)
                {
                    string autoTr = $"{TrMonths[m - 1]} {y} Envanteri";
                    string autoEn = $"{EnMonths[m - 1]} {y} Inventory";
                    if (string.IsNullOrWhiteSpace(pg.Name) ||
                        pg.Name.Equals(autoTr, StringComparison.OrdinalIgnoreCase) ||
                        pg.Name.Equals(autoEn, StringComparison.OrdinalIgnoreCase))
                    {
                        return $"{TrMonths[m - 1]} {y} Laptop Envanteri";
                    }
                }
            }
            string raw = (pg.Name ?? "").Trim();
            if (string.IsNullOrEmpty(raw)) return "Laptop Envanteri";
            if (raw.IndexOf("laptop", StringComparison.OrdinalIgnoreCase) >= 0) return raw;
            return raw + " (Laptop)";
        }

        public static bool MigrateSeparateLaptopInventory(InventoryStore store)
        {
            if (store == null) return false;
            if (store.Products == null) store.Products = new List<ProductItem>();
            if (store.Rooms == null) store.Rooms = new List<RoomData>();
            if (store.Pages == null) store.Pages = new List<InventoryPage>();
            if (store.LaptopProducts == null) store.LaptopProducts = new List<ProductItem>();
            if (store.LaptopRooms == null) store.LaptopRooms = new List<RoomData>();
            if (store.LaptopPages == null) store.LaptopPages = new List<InventoryPage>();
            if (string.IsNullOrWhiteSpace(store.ActiveInventoryType)) store.ActiveInventoryType = "general";

            bool changed = false;

            if (!store.LaptopSeparated)
            {
                changed = true;
                var laptopIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var p in store.Products)
                {
                    if (!string.IsNullOrEmpty(p.Id) && IsLaptopProduct(p.Name))
                        laptopIds.Add(p.Id);
                }

                Action<List<RoomData>> scanSerialIds = list =>
                {
                    if (list == null) return;
                    foreach (var r in list)
                    {
                        if (r.Items == null) continue;
                        foreach (var it in r.Items)
                        {
                            if (!string.IsNullOrEmpty(it.ProductId) &&
                                ((it.Serials != null && it.Serials.Count > 0) || IsLaptopProduct(it.ProductName)))
                            {
                                laptopIds.Add(it.ProductId);
                            }
                        }
                    }
                };
                scanSerialIds(store.Rooms);
                foreach (var pg in store.Pages) scanSerialIds(pg.Rooms);

                // Laptop ürünlerini Genel katalogdan Laptop kataloğuna taşı
                var toMoveProducts = store.Products.Where(p => !string.IsNullOrEmpty(p.Id) && laptopIds.Contains(p.Id)).ToList();
                foreach (var lp in toMoveProducts)
                {
                    if (!store.LaptopProducts.Any(x => x.Id == lp.Id))
                        store.LaptopProducts.Add(lp);
                }
                store.Products.RemoveAll(p => !string.IsNullOrEmpty(p.Id) && laptopIds.Contains(p.Id));

                // Sayfalar varsa her sayfanın laptop kopyasını oluştur ve genel sayfalardan laptopları çıkar
                if (store.Pages.Count > 0)
                {
                    var processedRoomLists = new HashSet<List<RoomData>>();
                    foreach (var pg in store.Pages)
                    {
                        if (pg.Rooms == null) pg.Rooms = new List<RoomData>();
                        processedRoomLists.Add(pg.Rooms);
                        var lapRooms = ExtractLaptopRoomsInPlace(pg.Rooms, laptopIds);
                        if (lapRooms.Count == 0)
                        {
                            lapRooms.Add(new RoomData
                            {
                                Id = "lr_inventory",
                                Name = "inventory",
                                Note = "Laptop Envanter Odası"
                            });
                        }

                        var lapPage = new InventoryPage
                        {
                            Id = "lp_" + pg.Id,
                            Name = ConvertPageNameToLaptopName(pg),
                            MonthKey = pg.MonthKey ?? "",
                            CreatedAt = pg.CreatedAt ?? DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
                            Rooms = lapRooms
                        };
                        store.LaptopPages.Add(lapPage);
                    }

                    if (!processedRoomLists.Contains(store.Rooms))
                    {
                        ExtractLaptopRoomsInPlace(store.Rooms, laptopIds);
                    }

                    var matchedActiveLap = store.LaptopPages.FirstOrDefault(p => p.Id == "lp_" + store.ActivePageId)
                        ?? store.LaptopPages.LastOrDefault();
                    if (matchedActiveLap != null)
                    {
                        store.LaptopActivePageId = matchedActiveLap.Id;
                        store.LaptopRooms = matchedActiveLap.Rooms;
                    }
                }
                else
                {
                    // Henüz aylık sayfa yoksa (ilk kurulum / eski format)
                    var lapRooms = ExtractLaptopRoomsInPlace(store.Rooms, laptopIds);
                    if (lapRooms.Count == 0)
                    {
                        lapRooms.Add(new RoomData
                        {
                            Id = "lr_inventory",
                            Name = "inventory",
                            Note = "Laptop Envanter Odası"
                        });
                    }
                    store.LaptopRooms = lapRooms;
                }

                store.LaptopSeparated = true;
            }

            if (store.LaptopRooms.Count == 0 && store.LaptopPages.Count == 0)
            {
                store.LaptopRooms.Add(new RoomData
                {
                    Id = "lr_inventory",
                    Name = "inventory",
                    Note = "Laptop Envanter Odası"
                });
                changed = true;
            }

            SyncProductNameSnapshots(store);
            return changed;
        }

        private static InventoryPage EnsureCurrentMonthPageForSection(
            List<InventoryPage> pages,
            ref List<RoomData> rooms,
            ref string activePageId,
            bool isLaptop,
            DateTime now,
            bool activateCurrentMonth)
        {
            if (rooms == null) rooms = new List<RoomData>();
            string monthKey = now.ToString("yyyy-MM");
            string defaultName = GetDefaultMonthlyPageName(now, false, isLaptop);
            string idPrefix = isLaptop ? "lp_page_" : "page_";

            if (pages.Count == 0)
            {
                var migrated = new InventoryPage
                {
                    Id = idPrefix + monthKey.Replace("-", "_"),
                    Name = defaultName,
                    MonthKey = monthKey,
                    CreatedAt = now.ToString("yyyy-MM-ddTHH:mm:ss"),
                    Rooms = CloneRooms(rooms, false)
                };
                pages.Add(migrated);
                activePageId = migrated.Id;
                rooms = migrated.Rooms;
                return migrated;
            }

            var currentMonthPage = pages.FirstOrDefault(p =>
                string.Equals(p.MonthKey, monthKey, StringComparison.OrdinalIgnoreCase));

            if (currentMonthPage == null)
            {
                Func<InventoryPage, bool> hasNonZero = pg =>
                    pg != null && pg.Rooms != null &&
                    pg.Rooms.Any(r => r.Items != null && r.Items.Any(it => it.Quantity > 0));

                var sourcePage =
                    pages.LastOrDefault(p => !string.IsNullOrEmpty(p.MonthKey) && hasNonZero(p)) ??
                    pages.LastOrDefault(p => hasNonZero(p)) ??
                    pages.LastOrDefault();

                currentMonthPage = new InventoryPage
                {
                    Id = idPrefix + monthKey.Replace("-", "_"),
                    Name = defaultName,
                    MonthKey = monthKey,
                    CreatedAt = now.ToString("yyyy-MM-ddTHH:mm:ss"),
                    Rooms = CloneRooms(sourcePage != null ? sourcePage.Rooms : rooms, false)
                };
                pages.Add(currentMonthPage);
            }

            string existingActiveId = activePageId;
            InventoryPage target = activateCurrentMonth
                ? currentMonthPage
                : (pages.FirstOrDefault(p => p.Id == existingActiveId) ?? currentMonthPage);

            if (target.Rooms == null) target.Rooms = new List<RoomData>();
            activePageId = target.Id;
            rooms = target.Rooms;
            return target;
        }

        public static InventoryPage EnsureCurrentMonthPage(InventoryStore store, DateTime? nowOverride = null, bool activateCurrentMonth = true)
        {
            if (store == null) return null;
            if (store.Pages == null) store.Pages = new List<InventoryPage>();
            if (store.Rooms == null) store.Rooms = new List<RoomData>();
            if (store.LaptopPages == null) store.LaptopPages = new List<InventoryPage>();
            if (store.LaptopRooms == null) store.LaptopRooms = new List<RoomData>();

            DateTime now = nowOverride ?? DateTime.Now;

            var genRooms = store.Rooms;
            var genActiveId = store.ActivePageId;
            var genPage = EnsureCurrentMonthPageForSection(store.Pages, ref genRooms, ref genActiveId, false, now, activateCurrentMonth);
            store.Rooms = genRooms;
            store.ActivePageId = genActiveId;

            var lapRooms = store.LaptopRooms;
            var lapActiveId = store.LaptopActivePageId;
            var lapPage = EnsureCurrentMonthPageForSection(store.LaptopPages, ref lapRooms, ref lapActiveId, true, now, activateCurrentMonth);
            store.LaptopRooms = lapRooms;
            store.LaptopActivePageId = lapActiveId;

            SyncProductNameSnapshots(store);
            return store.IsLaptopMode ? lapPage : genPage;
        }

        public static InventoryPage SwitchActivePage(InventoryStore store, string pageId)
        {
            if (store == null || store.CurrentPages == null) return null;
            SyncActivePageRooms(store);
            var target = store.CurrentPages.FirstOrDefault(p => p.Id == pageId);
            if (target == null) return null;
            if (target.Rooms == null) target.Rooms = new List<RoomData>();
            store.CurrentActivePageId = target.Id;
            store.CurrentRooms = target.Rooms;
            return target;
        }

        public static InventoryPage CreateManualPage(InventoryStore store, string pageName, string copyMode)
        {
            SyncActivePageRooms(store);
            var sourceRooms = store.CurrentRooms;
            List<RoomData> newRooms;
            if (copyMode == "copy_with_qty")
                newRooms = CloneRooms(sourceRooms, false);
            else if (copyMode == "copy_zero_qty")
                newRooms = CloneRooms(sourceRooms, true);
            else
                newRooms = new List<RoomData>();

            var page = new InventoryPage
            {
                Id = (store.IsLaptopMode ? "lp_page_" : "page_") + Guid.NewGuid().ToString("N").Substring(0, 10),
                Name = (pageName ?? "").Trim(),
                MonthKey = "",
                CreatedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss"),
                Rooms = newRooms
            };
            store.CurrentPages.Add(page);
            store.CurrentActivePageId = page.Id;
            store.CurrentRooms = page.Rooms;
            SyncProductNameSnapshots(store);
            return page;
        }

        public static string GetComparisonStatusLabel(string statusCode, bool isEn)
        {
            switch (statusCode)
            {
                case "new": return isEn ? "New Item" : "Yeni Ürün";
                case "increase": return isEn ? "Increase" : "Artış";
                case "decrease": return isEn ? "Decrease" : "Azalış";
                default: return isEn ? "Unchanged" : "Sabit";
            }
        }

        private static string CanonicalProductKey(string productId, string productName)
        {
            string cleanName = string.Join(" ", (productName ?? "").Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
            if (!string.IsNullOrEmpty(cleanName))
                return LocalizeText(cleanName, true).ToLowerInvariant();
            return (productId ?? "").ToLowerInvariant();
        }

        public static List<ComparisonRow> BuildComparison(InventoryStore store, InventoryPage page1, InventoryPage page2)
        {
            var map = new Dictionary<string, ComparisonRow>(StringComparer.OrdinalIgnoreCase);
            var productLookup = new Dictionary<string, ProductItem>(StringComparer.OrdinalIgnoreCase);
            if (store.CurrentProducts != null)
            {
                foreach (var p in store.CurrentProducts)
                {
                    if (!string.IsNullOrEmpty(p.Id)) productLookup[p.Id] = p;
                }
            }

            Action<InventoryPage, bool> accumulate = (pg, isFirst) =>
            {
                if (pg == null || pg.Rooms == null) return;
                foreach (var room in pg.Rooms)
                {
                    if (room.Items == null) continue;
                    foreach (var entry in room.Items)
                    {
                        ProductItem prod = null;
                        if (!string.IsNullOrEmpty(entry.ProductId))
                            productLookup.TryGetValue(entry.ProductId, out prod);

                        string resolvedName = prod != null ? prod.Name : (!string.IsNullOrEmpty(entry.ProductName) ? entry.ProductName : entry.ProductId);
                        if (string.IsNullOrWhiteSpace(resolvedName)) continue;

                        string key = CanonicalProductKey(entry.ProductId, resolvedName);
                        if (!map.TryGetValue(key, out ComparisonRow row))
                        {
                            row = new ComparisonRow
                            {
                                ProductKey = key,
                                ProductId = prod != null ? prod.Id : (entry.ProductId ?? ""),
                                ProductName = resolvedName,
                                Qty1 = 0,
                                Qty2 = 0
                            };
                            map[key] = row;
                        }
                        if (isFirst) row.Qty1 += Math.Max(0, entry.Quantity);
                        else row.Qty2 += Math.Max(0, entry.Quantity);
                    }
                }
            };

            accumulate(page1, true);
            accumulate(page2, false);

            var list = new List<ComparisonRow>();
            foreach (var row in map.Values)
            {
                if (row.Qty1 == 0 && row.Qty2 == 0)
                {
                    row.StatusCode = "same";
                }
                else if (row.Qty1 == 0 && row.Qty2 > 0)
                {
                    row.StatusCode = "new";
                }
                else if (row.Qty2 > row.Qty1)
                {
                    row.StatusCode = "increase";
                }
                else if (row.Qty2 < row.Qty1)
                {
                    row.StatusCode = "decrease";
                }
                else
                {
                    row.StatusCode = "same";
                }
                list.Add(row);
            }

            Func<string, int> orderWeight = code =>
            {
                switch (code)
                {
                    case "new": return 0;
                    case "increase": return 1;
                    case "decrease": return 2;
                    default: return 3;
                }
            };

            return list
                .OrderBy(x => orderWeight(x.StatusCode))
                .ThenBy(x => x.ProductName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static void SaveStore(InventoryStore store)
        {
            try
            {
                SyncActivePageRooms(store);
                XmlSerializer serializer = new XmlSerializer(typeof(InventoryStore));
                using (StreamWriter sw = new StreamWriter(DataFilePath, false, Encoding.UTF8))
                {
                    serializer.Serialize(sw, store);
                }
            }
            catch (Exception ex)
            {
                string title = store.Language == "en" ? "Save Error" : "Kayıt Hatası";
                MessageBox.Show(ex.Message, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        public static InventoryStore LoadStore()
        {
            try
            {
                if (File.Exists(DataFilePath))
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(InventoryStore));
                    using (StreamReader sr = new StreamReader(DataFilePath, Encoding.UTF8))
                    {
                        var loaded = (InventoryStore)serializer.Deserialize(sr);
                        if (loaded != null && (loaded.Rooms.Count > 0 || loaded.Products.Count > 0 || (loaded.Pages != null && loaded.Pages.Count > 0) || (loaded.LaptopProducts != null && loaded.LaptopProducts.Count > 0) || (loaded.LaptopPages != null && loaded.LaptopPages.Count > 0)))
                        {
                            if (string.IsNullOrEmpty(loaded.Language)) loaded.Language = "tr";
                            bool migrated = MigrateSeparateLaptopInventory(loaded);
                            int beforeGen = loaded.Pages != null ? loaded.Pages.Count : 0;
                            int beforeLap = loaded.LaptopPages != null ? loaded.LaptopPages.Count : 0;
                            EnsureCurrentMonthPage(loaded, null, true);
                            if (migrated || loaded.Pages.Count != beforeGen || loaded.LaptopPages.Count != beforeLap)
                                SaveStore(loaded);
                            return loaded;
                        }
                    }
                }
            }
            catch { }

            var initial = SeedData.CreateInitialStore(true);
            EnsureCurrentMonthPage(initial, null, true);
            SaveStore(initial);
            return initial;
        }
    }

    // =========================================================================
    // MAIN DESKTOP WINDOW
    // =========================================================================
    public class MainForm : Form
    {
        private InventoryStore store;
        private string activeTab = "rooms";
        private string currentRoomId = null;
        private string generalRoomId = null;
        private string laptopRoomId = null;

        private bool IsEN => store.Language == "en";
        private bool IsLaptopMode => store != null && store.IsLaptopMode;
        private string T(string tr, string en) => IsEN ? en : tr;
        private string L(string raw) => AppHelper.LocalizeText(raw, IsEN);

        // Dynamic Theme Palette
        private Color ColPrimary => AppHelper.GetPrimaryColor(store.ColorTheme, store.DarkMode);
        private Color ColPrimaryFore => AppHelper.GetPrimaryForeColor(store.ColorTheme, store.DarkMode);
        private Color ColSecondary => AppHelper.GetSecondaryColor(store.ColorTheme, store.DarkMode);
        private Color ColSecondaryFore => AppHelper.GetSecondaryForeColor(store.ColorTheme, store.DarkMode);
        private Color ColPrimarySoft => AppHelper.GetPrimarySoftBg(store.ColorTheme, store.DarkMode);

        private Color ColBg => AppHelper.GetBgColor(store.ColorTheme, store.DarkMode);
        private Color ColCard => AppHelper.GetCardColor(store.ColorTheme, store.DarkMode);
        private Color ColSurfaceAlt => AppHelper.GetSurfaceAltColor(store.ColorTheme, store.DarkMode);
        private Color ColInputBg => AppHelper.GetInputBgColor(store.ColorTheme, store.DarkMode);
        private Color ColTextDark => store.DarkMode ? Color.FromArgb(248, 250, 252) : Color.FromArgb(15, 23, 42);
        private Color ColTextMuted => store.DarkMode ? Color.FromArgb(161, 161, 170) : Color.FromArgb(82, 82, 91);
        private Color ColBorder => AppHelper.GetBorderColor(store.ColorTheme, store.DarkMode);
        private Color ColDanger => store.DarkMode ? Color.FromArgb(251, 113, 133) : Color.FromArgb(220, 38, 38);
        private Color ColDangerBg => store.DarkMode ? Color.FromArgb(64, 14, 22) : Color.FromArgb(254, 226, 226);
        private Color ColSuccess => store.DarkMode ? Color.FromArgb(74, 222, 128) : Color.FromArgb(21, 128, 61);
        private Color ColSuccessBg => store.DarkMode ? Color.FromArgb(14, 52, 30) : Color.FromArgb(220, 252, 231);

        // UI Controls
        private Panel topBar;
        private Label lblTopLeftSettings; // KUTUCUKSIZ SADECE YAZI AYARLAR TUŞU
        private Label lblLogoDivider;
        private Label lblLogo;
        private Button btnModeGeneral;
        private Button btnModeLaptop;
        private Button btnImportExcel;
        private Button btnExportCsv;

        // Navigation Tabs Bar
        private Panel navBar;
        private Button btnTabRooms;
        private Button btnTabCatalog;
        private Button btnTabSummary;
        private Button btnTabCompare;
        private Label lblInventoryBadge;

        // Monthly Pages Bar
        private Panel pageBar;
        private Label lblPagesPrefix;
        private SmoothFlowPanel pagesFlowPanel;
        private Panel pageRightControls;
        private Button btnAddPage;
        private Button btnRenamePage;
        private Button btnDeletePage;

        // Comparison Module Controls
        private Panel comparePanel;
        private Panel compareTopBar;
        private Label lblCompareTitle;
        private Label lblCmp1;
        private ComboBox cmbComparePage1;
        private Button btnSwapCompare;
        private Label lblCmp2;
        private ComboBox cmbComparePage2;
        private Label lblCmpStatus;
        private ComboBox cmbCompareStatus;
        private Label lblCmpSearch;
        private TextBox txtCompareSearch;
        private Button btnExportCompare;
        private FlowLayoutPanel compareKpiPanel;
        private Label lblCompareNotice;
        private DataGridView dgvCompare;
        private bool suppressCompareEvents = false;
        private string selectedComparePage1Id = null;
        private string selectedComparePage2Id = null;
        private List<ComparisonRow> lastComparisonRows = new List<ComparisonRow>();

        private Panel sidebarPanel;
        private Panel sidebarTop;
        private Label lblRoomsHeader;
        private Button btnAddRoom;
        private Label lblRoomSearchHint;
        private TextBox txtRoomSearch;
        private SmoothFlowPanel roomsListPanel;

        private Panel mainArea;
        private Panel contentHeaderPanel;
        private Label lblContentTitle;
        private Label lblContentStats;
        private Label lblProdSearch;
        private Button btnEditRoom;
        private Button btnDeleteRoom;
        private Button btnPrimaryAction;
        private TextBox txtProductSearch;
        private Button btnViewList;
        private Button btnViewGrid;

        private SmoothFlowPanel mainCardsPanel;

        public MainForm()
        {
            this.Size = new Size(1340, 820);
            this.MinimumSize = new Size(1160, 640);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            this.DoubleBuffered = true;

            store = AppHelper.LoadStore();
            generalRoomId = store.Rooms.FirstOrDefault()?.Id;
            laptopRoomId = store.LaptopRooms.FirstOrDefault()?.Id;
            currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;

            BuildUI();
            ApplyThemeAndLanguage();
            RefreshAll();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            AppHelper.ApplyWindowTitleBarTheme(this, store != null && store.DarkMode);
        }

        private void BuildUI()
        {
            // 1. TOP HEADER BAR (Ayarlar | Başlık | [ Genel Envanter ] [ Laptop Envanteri ] --- [ Excel Yükle ] [ Excel İndir ])
            topBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                Padding = new Padding(14, 8, 16, 8)
            };
            topBar.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawLine(p, 0, topBar.Height - 1, topBar.Width, topBar.Height - 1);
            };

            // SOL ÜST: KUTUCUKSUZ SADECE YAZI "Ayarlar" / "Settings"
            lblTopLeftSettings = new Label
            {
                Text = "Ayarlar",
                Location = new Point(16, 18),
                AutoSize = true,
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            lblTopLeftSettings.Click += (s, e) => OpenTopLeftSettingsDialog();
            lblTopLeftSettings.MouseEnter += (s, e) => lblTopLeftSettings.ForeColor = ColSecondary;
            lblTopLeftSettings.MouseLeave += (s, e) => lblTopLeftSettings.ForeColor = ColTextDark;
            topBar.Controls.Add(lblTopLeftSettings);

            // Divider line between Settings text and Logo
            lblLogoDivider = new Label
            {
                Text = "|",
                Location = new Point(88, 17),
                AutoSize = true,
                Font = new Font("Segoe UI", 11f, FontStyle.Regular),
                ForeColor = Color.Gray
            };
            topBar.Controls.Add(lblLogoDivider);

            // Title
            lblLogo = new Label
            {
                Text = "Envanter Sayım",
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                AutoSize = true,
                Location = new Point(108, 17)
            };
            topBar.Controls.Add(lblLogo);

            // 2 AYRI ENVANTER GEÇİŞ BUTONLARI (GENEL ENVANTER vs LAPTOP ENVANTERİ)
            btnModeGeneral = new Button
            {
                Text = "",
                Size = new Size(156, 38),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnModeGeneral.FlatAppearance.BorderSize = 1;
            btnModeGeneral.Click += (s, e) => SwitchInventoryMode("general");

            btnModeLaptop = new Button
            {
                Text = "",
                Size = new Size(162, 38),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnModeLaptop.FlatAppearance.BorderSize = 1;
            btnModeLaptop.Click += (s, e) => SwitchInventoryMode("laptop");

            topBar.Controls.Add(btnModeGeneral);
            topBar.Controls.Add(btnModeLaptop);
            topBar.Resize += (s, e) => LayoutTopBar();

            // Right Actions: Context-Aware Excel Import & Export
            FlowLayoutPanel rightActions = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(0, 3, 0, 0)
            };

            btnExportCsv = new Button
            {
                Text = "",
                Size = new Size(138, 38),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(8, 0, 0, 0)
            };
            btnExportCsv.FlatAppearance.BorderSize = 0;
            btnExportCsv.Click += (s, e) => ExportToExcel();

            btnImportExcel = new Button
            {
                Text = "",
                Size = new Size(138, 38),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Margin = new Padding(6, 0, 0, 0)
            };
            btnImportExcel.FlatAppearance.BorderSize = 1;
            btnImportExcel.Click += (s, e) => ImportFromExcel();

            rightActions.Controls.Add(btnExportCsv);
            rightActions.Controls.Add(btnImportExcel);
            topBar.Controls.Add(rightActions);

            // 1A. NAVIGATION TABS BAR (Odalar | Ürün/Laptop Havuzu | Özet | Ayları Karşılaştır + Durum Rozeti)
            navBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 46,
                Padding = new Padding(14, 4, 16, 4)
            };
            navBar.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawLine(p, 0, navBar.Height - 1, navBar.Width, navBar.Height - 1);
            };

            btnTabRooms = CreateTabButton("", 16, 108);
            btnTabRooms.Height = 34;
            btnTabRooms.Click += (s, e) => SwitchTab("rooms");

            btnTabCatalog = CreateTabButton("", 130, 128);
            btnTabCatalog.Height = 34;
            btnTabCatalog.Click += (s, e) => SwitchTab("catalog");

            btnTabSummary = CreateTabButton("", 264, 118);
            btnTabSummary.Height = 34;
            btnTabSummary.Click += (s, e) => SwitchTab("summary");

            btnTabCompare = CreateTabButton("", 388, 152);
            btnTabCompare.Height = 34;
            btnTabCompare.Click += (s, e) => SwitchTab("compare");

            lblInventoryBadge = new Label
            {
                Text = "",
                Dock = DockStyle.Right,
                AutoSize = false,
                Width = 430,
                TextAlign = ContentAlignment.MiddleRight,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold)
            };

            navBar.Controls.Add(btnTabRooms);
            navBar.Controls.Add(btnTabCatalog);
            navBar.Controls.Add(btnTabSummary);
            navBar.Controls.Add(btnTabCompare);
            navBar.Controls.Add(lblInventoryBadge);
            navBar.Resize += (s, e) => LayoutTopBar();

            // 1B. MONTHLY INVENTORY PAGES BAR (OTOMATİK AYLIK SAYFALAR + YENİ SAYFA EKLE)
            pageBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 48,
                Padding = new Padding(14, 6, 16, 6)
            };
            pageBar.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawLine(p, 0, pageBar.Height - 1, pageBar.Width, pageBar.Height - 1);
            };

            lblPagesPrefix = new Label
            {
                Text = "",
                Dock = DockStyle.Left,
                AutoSize = false,
                Width = 128,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold)
            };

            pageRightControls = new Panel
            {
                Dock = DockStyle.Right,
                Width = 310
            };

            btnAddPage = new Button
            {
                Text = "",
                Location = new Point(4, 2),
                Size = new Size(158, 32),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnAddPage.FlatAppearance.BorderSize = 0;
            btnAddPage.Click += (s, e) => OpenNewPageDialog();

            btnRenamePage = new Button
            {
                Text = "",
                Location = new Point(168, 2),
                Size = new Size(76, 32),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnRenamePage.FlatAppearance.BorderSize = 1;
            btnRenamePage.Click += (s, e) => OpenRenamePageDialog();

            btnDeletePage = new Button
            {
                Text = "",
                Location = new Point(250, 2),
                Size = new Size(56, 32),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnDeletePage.FlatAppearance.BorderSize = 0;
            btnDeletePage.Click += (s, e) => DeleteActivePage();

            pageRightControls.Controls.AddRange(new Control[] { btnAddPage, btnRenamePage, btnDeletePage });

            pagesFlowPanel = new SmoothFlowPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(0, 1, 0, 0)
            };

            pageBar.Controls.Add(pagesFlowPanel);
            pageBar.Controls.Add(pageRightControls);
            pageBar.Controls.Add(lblPagesPrefix);

            // 2. LEFT SIDEBAR (ROOMS)
            sidebarPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = 290,
                Padding = new Padding(12)
            };
            sidebarPanel.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawLine(p, sidebarPanel.Width - 1, 0, sidebarPanel.Width - 1, sidebarPanel.Height);
            };

            sidebarTop = new Panel
            {
                Dock = DockStyle.Top,
                Height = 115
            };

            lblRoomsHeader = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Location = new Point(4, 6),
                AutoSize = true
            };

            btnAddRoom = new Button
            {
                Text = "",
                Location = new Point(4, 28),
                Size = new Size(256, 38),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnAddRoom.FlatAppearance.BorderSize = 0;
            btnAddRoom.Click += (s, e) => OpenRoomDialog(null);

            lblRoomSearchHint = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                Location = new Point(4, 74),
                AutoSize = true
            };

            txtRoomSearch = new TextBox
            {
                Location = new Point(66, 71),
                Size = new Size(194, 26),
                Font = new Font("Segoe UI", 9.5f),
                BorderStyle = BorderStyle.FixedSingle
            };
            txtRoomSearch.TextChanged += (s, e) => RenderRoomsSidebar();

            sidebarTop.Controls.Add(lblRoomsHeader);
            sidebarTop.Controls.Add(btnAddRoom);
            sidebarTop.Controls.Add(lblRoomSearchHint);
            sidebarTop.Controls.Add(txtRoomSearch);

            roomsListPanel = new SmoothFlowPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(0, 4, 0, 12)
            };

            sidebarPanel.Controls.Add(roomsListPanel);
            sidebarPanel.Controls.Add(sidebarTop);

            // 3. MAIN CONTENT AREA
            mainArea = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16)
            };

            contentHeaderPanel = new Panel
            {
                Dock = DockStyle.Top,
                Height = 112
            };
            contentHeaderPanel.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawRectangle(p, 0, 0, contentHeaderPanel.Width - 1, contentHeaderPanel.Height - 1);
            };

            lblContentTitle = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 15f, FontStyle.Bold),
                Location = new Point(16, 12),
                AutoSize = true
            };

            lblContentStats = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Location = new Point(18, 42),
                AutoSize = true
            };

            btnEditRoom = new Button
            {
                Text = "",
                Size = new Size(115, 30),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnEditRoom.FlatAppearance.BorderSize = 0;
            btnEditRoom.Click += (s, e) =>
            {
                var room = store.CurrentRooms.FirstOrDefault(r => r.Id == currentRoomId);
                if (room != null) OpenRoomDialog(room);
            };

            btnDeleteRoom = new Button
            {
                Text = "",
                Size = new Size(96, 30),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnDeleteRoom.FlatAppearance.BorderSize = 0;
            btnDeleteRoom.Click += (s, e) => DeleteCurrentRoom();

            btnPrimaryAction = new Button
            {
                Text = "",
                Size = new Size(195, 40),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnPrimaryAction.FlatAppearance.BorderSize = 0;
            btnPrimaryAction.Click += (s, e) => OnPrimaryActionClicked();

            lblProdSearch = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Location = new Point(18, 76),
                AutoSize = true
            };

            txtProductSearch = new TextBox
            {
                Location = new Point(172, 73),
                Size = new Size(255, 28),
                Font = new Font("Segoe UI", 10f),
                BorderStyle = BorderStyle.FixedSingle
            };
            txtProductSearch.TextChanged += (s, e) => RenderMainCards();

            btnViewList = new Button
            {
                Text = "",
                Size = new Size(135, 32),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnViewList.FlatAppearance.BorderSize = 1;
            btnViewList.Click += (s, e) => SetViewMode("list");

            btnViewGrid = new Button
            {
                Text = "",
                Size = new Size(135, 32),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnViewGrid.FlatAppearance.BorderSize = 1;
            btnViewGrid.Click += (s, e) => SetViewMode("grid");

            contentHeaderPanel.Controls.Add(lblContentTitle);
            contentHeaderPanel.Controls.Add(lblContentStats);
            contentHeaderPanel.Controls.Add(btnEditRoom);
            contentHeaderPanel.Controls.Add(btnDeleteRoom);
            contentHeaderPanel.Controls.Add(btnPrimaryAction);
            contentHeaderPanel.Controls.Add(lblProdSearch);
            contentHeaderPanel.Controls.Add(txtProductSearch);
            contentHeaderPanel.Controls.Add(btnViewList);
            contentHeaderPanel.Controls.Add(btnViewGrid);

            contentHeaderPanel.Resize += (s, e) => LayoutContentHeader();

            mainCardsPanel = new SmoothFlowPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Padding = new Padding(0, 12, 0, 20)
            };
            mainCardsPanel.Resize += (s, e) => AdjustListCardWidths();

            mainArea.Controls.Add(mainCardsPanel);
            mainArea.Controls.Add(contentHeaderPanel);

            // 4. COMPARISON MODULE PANEL (ITEM BAZLI AYLIK KARŞILAŞTIRMA)
            BuildComparisonPanel();
            mainArea.Controls.Add(comparePanel);

            this.Controls.Add(mainArea);
            this.Controls.Add(sidebarPanel);
            this.Controls.Add(pageBar);
            this.Controls.Add(navBar);
            this.Controls.Add(topBar);

            LayoutContentHeader();
        }

        private void BuildComparisonPanel()
        {
            comparePanel = new Panel
            {
                Dock = DockStyle.Fill,
                Visible = false,
                Padding = new Padding(0)
            };

            compareTopBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 116,
                Padding = new Padding(16, 12, 16, 10)
            };
            compareTopBar.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawLine(p, 0, compareTopBar.Height - 1, compareTopBar.Width, compareTopBar.Height - 1);
            };

            lblCompareTitle = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 14.5f, FontStyle.Bold),
                Location = new Point(16, 10),
                AutoSize = true
            };

            btnExportCompare = new Button
            {
                Text = "",
                Size = new Size(190, 34),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Top | AnchorStyles.Right
            };
            btnExportCompare.FlatAppearance.BorderSize = 0;
            btnExportCompare.Click += (s, e) => ExportComparisonToExcel();

            lblCmp1 = new Label { Text = "", Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Location = new Point(16, 48), AutoSize = true };
            cmbComparePage1 = new ComboBox
            {
                Location = new Point(16, 68),
                Size = new Size(220, 30),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            cmbComparePage1.SelectedIndexChanged += (s, e) =>
            {
                if (suppressCompareEvents) return;
                if (cmbComparePage1.SelectedIndex >= 0 && cmbComparePage1.SelectedIndex < store.CurrentPages.Count)
                    selectedComparePage1Id = store.CurrentPages[cmbComparePage1.SelectedIndex].Id;
                RenderComparisonTable();
            };

            btnSwapCompare = new Button
            {
                Text = "⇄",
                Location = new Point(244, 67),
                Size = new Size(38, 28),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnSwapCompare.FlatAppearance.BorderSize = 1;
            btnSwapCompare.Click += (s, e) =>
            {
                string tmp = selectedComparePage1Id;
                selectedComparePage1Id = selectedComparePage2Id;
                selectedComparePage2Id = tmp;
                RenderComparisonView();
            };

            lblCmp2 = new Label { Text = "", Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Location = new Point(290, 48), AutoSize = true };
            cmbComparePage2 = new ComboBox
            {
                Location = new Point(290, 68),
                Size = new Size(220, 30),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            cmbComparePage2.SelectedIndexChanged += (s, e) =>
            {
                if (suppressCompareEvents) return;
                if (cmbComparePage2.SelectedIndex >= 0 && cmbComparePage2.SelectedIndex < store.CurrentPages.Count)
                    selectedComparePage2Id = store.CurrentPages[cmbComparePage2.SelectedIndex].Id;
                RenderComparisonTable();
            };

            lblCmpStatus = new Label { Text = "", Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Location = new Point(526, 48), AutoSize = true };
            cmbCompareStatus = new ComboBox
            {
                Location = new Point(526, 68),
                Size = new Size(155, 30),
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.2f, FontStyle.Bold)
            };
            cmbCompareStatus.SelectedIndexChanged += (s, e) => { if (!suppressCompareEvents) RenderComparisonTable(); };

            lblCmpSearch = new Label { Text = "", Font = new Font("Segoe UI", 8.5f, FontStyle.Bold), Location = new Point(696, 48), AutoSize = true };
            txtCompareSearch = new TextBox
            {
                Location = new Point(696, 68),
                Size = new Size(220, 28),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 9.5f)
            };
            txtCompareSearch.TextChanged += (s, e) => { if (!suppressCompareEvents) RenderComparisonTable(); };

            compareTopBar.Resize += (s, e) =>
            {
                btnExportCompare.Location = new Point(Math.Max(340, compareTopBar.Width - btnExportCompare.Width - 16), 12);
                txtCompareSearch.Width = Math.Max(150, compareTopBar.Width - txtCompareSearch.Left - 16);
            };

            compareTopBar.Controls.AddRange(new Control[]
            {
                lblCompareTitle, btnExportCompare,
                lblCmp1, cmbComparePage1, btnSwapCompare, lblCmp2, cmbComparePage2,
                lblCmpStatus, cmbCompareStatus, lblCmpSearch, txtCompareSearch
            });

            compareKpiPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 62,
                Padding = new Padding(12, 10, 12, 6),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };

            lblCompareNotice = new Label
            {
                Dock = DockStyle.Top,
                Height = 36,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(18, 0, 18, 0),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Visible = false
            };

            dgvCompare = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BorderStyle = BorderStyle.None,
                EnableHeadersVisualStyles = false,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersHeight = 42,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            };
            dgvCompare.RowTemplate.Height = 38;
            dgvCompare.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColProduct", HeaderText = "Ürün Adı", FillWeight = 34 });
            dgvCompare.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColQty1", HeaderText = "1. Ay Miktarı", FillWeight = 18 });
            dgvCompare.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColQty2", HeaderText = "2. Ay Miktarı", FillWeight = 18 });
            dgvCompare.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColDiff", HeaderText = "Fark (+/-)", FillWeight = 14 });
            dgvCompare.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColStatus", HeaderText = "Durum", FillWeight = 16 });
            dgvCompare.Columns["ColQty1"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgvCompare.Columns["ColQty2"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgvCompare.Columns["ColDiff"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            dgvCompare.Columns["ColStatus"].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

            Panel tableWrap = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 4, 16, 16)
            };
            tableWrap.Controls.Add(dgvCompare);

            comparePanel.Controls.Add(tableWrap);
            comparePanel.Controls.Add(lblCompareNotice);
            comparePanel.Controls.Add(compareKpiPanel);
            comparePanel.Controls.Add(compareTopBar);
        }

        // =====================================================================
        // TOP-LEFT SETTINGS DIALOG (LANGUAGE + DARK/LIGHT + 4 SLEEK DUAL-COLOR THEMES)
        // =====================================================================
        private void OpenTopLeftSettingsDialog()
        {
            using (Form dlg = new Form())
            {
                dlg.Text = T("Ayarlar", "Settings");
                dlg.Size = new Size(460, 505);
                dlg.StartPosition = FormStartPosition.Manual;
                Point screenPt = this.PointToScreen(new Point(14, 58));
                dlg.Location = screenPt;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = ColCard;
                dlg.ForeColor = ColTextDark;
                dlg.Font = new Font("Segoe UI", 9.5f);
                dlg.HandleCreated += (s, e) => AppHelper.ApplyWindowTitleBarTheme(dlg, store.DarkMode);

                // 1. Language
                Label lblLang = new Label
                {
                    Text = T("Arayüz Dili", "Interface Language"),
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    ForeColor = ColTextDark,
                    Location = new Point(20, 16),
                    AutoSize = true
                };

                Button btnTR = new Button
                {
                    Text = "Türkçe (TR)",
                    Location = new Point(20, 42),
                    Size = new Size(195, 38),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = !IsEN ? ColPrimary : ColSurfaceAlt,
                    ForeColor = !IsEN ? ColPrimaryFore : ColTextDark,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnTR.FlatAppearance.BorderSize = 0;

                Button btnEN = new Button
                {
                    Text = "English (EN)",
                    Location = new Point(225, 42),
                    Size = new Size(195, 38),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = IsEN ? ColPrimary : ColSurfaceAlt,
                    ForeColor = IsEN ? ColPrimaryFore : ColTextDark,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnEN.FlatAppearance.BorderSize = 0;

                btnTR.Click += (s, e) =>
                {
                    store.Language = "tr";
                    AppHelper.SaveStore(store);
                    ApplyThemeAndLanguage();
                    RefreshAll();
                    dlg.Close();
                };

                btnEN.Click += (s, e) =>
                {
                    store.Language = "en";
                    AppHelper.SaveStore(store);
                    ApplyThemeAndLanguage();
                    RefreshAll();
                    dlg.Close();
                };

                // 2. Dark / Light Mode
                Label lblMode = new Label
                {
                    Text = T("Görünüm Modu", "Appearance Mode"),
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    ForeColor = ColTextDark,
                    Location = new Point(20, 96),
                    AutoSize = true
                };

                Button btnDark = new Button
                {
                    Text = T("Koyu Mod", "Dark Mode"),
                    Location = new Point(20, 122),
                    Size = new Size(195, 38),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = store.DarkMode ? ColPrimary : ColSurfaceAlt,
                    ForeColor = store.DarkMode ? ColPrimaryFore : ColTextDark,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnDark.FlatAppearance.BorderSize = 0;

                Button btnLight = new Button
                {
                    Text = T("Açık Mod", "Light Mode"),
                    Location = new Point(225, 122),
                    Size = new Size(195, 38),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = !store.DarkMode ? ColPrimary : ColSurfaceAlt,
                    ForeColor = !store.DarkMode ? ColPrimaryFore : ColTextDark,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnLight.FlatAppearance.BorderSize = 0;

                btnDark.Click += (s, e) =>
                {
                    store.DarkMode = true;
                    AppHelper.SaveStore(store);
                    AppHelper.ApplyWindowTitleBarTheme(this, true);
                    ApplyThemeAndLanguage();
                    RefreshAll();
                    dlg.Close();
                };

                btnLight.Click += (s, e) =>
                {
                    store.DarkMode = false;
                    AppHelper.SaveStore(store);
                    AppHelper.ApplyWindowTitleBarTheme(this, false);
                    ApplyThemeAndLanguage();
                    RefreshAll();
                    dlg.Close();
                };

                // 3. 4 Sleek Dual-Color Options (Starting with Pure Black)
                Label lblColors = new Label
                {
                    Text = T("4 İkili Renk Seçeneği", "4 Dual-Color Theme Options"),
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    ForeColor = ColTextDark,
                    Location = new Point(20, 178),
                    AutoSize = true
                };

                string[] themeNames = new[]
                {
                    T("1) Saf Siyah & Beyaz (Mat Karbon)", "1) Pure Black & White (Matte Carbon)"),
                    T("2) Siyah & Altın", "2) Matte Black & Gold"),
                    T("3) Siyah & Kırmızı", "3) Obsidian Black & Red"),
                    T("4) Gece Mavisi & Turkuaz", "4) Midnight Blue & Cyan")
                };

                dlg.Controls.AddRange(new Control[] { lblLang, btnTR, btnEN, lblMode, btnDark, btnLight, lblColors });

                for (int i = 0; i < 4; i++)
                {
                    int idx = i;
                    bool isCurrent = store.ColorTheme == idx;
                    Color pCol = AppHelper.GetPrimaryColor(idx, store.DarkMode);
                    Color pFore = AppHelper.GetPrimaryForeColor(idx, store.DarkMode);
                    Color sCol = AppHelper.GetSecondaryColor(idx, store.DarkMode);
                    Color bgCol = AppHelper.GetBgColor(idx, store.DarkMode);

                    Button btnTheme = new Button
                    {
                        Text = (isCurrent ? "✓  " : "    ") + themeNames[idx],
                        Location = new Point(20, 206 + (idx * 44)),
                        Size = new Size(400, 38),
                        TextAlign = ContentAlignment.MiddleLeft,
                        Padding = new Padding(12, 0, 0, 0),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = isCurrent ? pCol : bgCol,
                        ForeColor = isCurrent ? pFore : ColTextDark,
                        Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                        Cursor = Cursors.Hand
                    };
                    btnTheme.FlatAppearance.BorderColor = isCurrent ? sCol : ColBorder;
                    btnTheme.FlatAppearance.BorderSize = isCurrent ? 2 : 1;

                    btnTheme.Paint += (sender, pe) =>
                    {
                        using (SolidBrush b1 = new SolidBrush(bgCol))
                        using (SolidBrush b2 = new SolidBrush(pCol))
                        using (Pen borderPen = new Pen(Color.Gray, 1f))
                        {
                            pe.Graphics.FillRectangle(b1, btnTheme.Width - 62, 8, 22, 22);
                            pe.Graphics.DrawRectangle(borderPen, btnTheme.Width - 62, 8, 22, 22);
                            pe.Graphics.FillRectangle(b2, btnTheme.Width - 34, 8, 22, 22);
                            pe.Graphics.DrawRectangle(borderPen, btnTheme.Width - 34, 8, 22, 22);
                        }
                    };

                    btnTheme.Click += (s, e) =>
                    {
                        store.ColorTheme = idx;
                        AppHelper.SaveStore(store);
                        ApplyThemeAndLanguage();
                        RefreshAll();
                        dlg.Close();
                    };

                    dlg.Controls.Add(btnTheme);
                }

                // 4. Bottom Data Controls (Sadece aktif envanteri geri yükler / sıfırlar)
                Button btnRestoreInventory = new Button
                {
                    Text = IsLaptopMode
                        ? T("Varsayılan Laptopları Yükle", "Restore Default Laptops")
                        : T("Inventory Odasını Geri Yükle", "Restore Default Inventory"),
                    Location = new Point(20, 398),
                    Size = new Size(215, 36),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColSurfaceAlt,
                    ForeColor = ColTextDark,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnRestoreInventory.FlatAppearance.BorderSize = 0;
                btnRestoreInventory.Click += (s, e) =>
                {
                    var seed = SeedData.CreateInitialStore(store.DarkMode);
                    AppHelper.ClearImageCache();
                    if (IsLaptopMode)
                    {
                        store.LaptopProducts = seed.LaptopProducts;
                        store.LaptopRooms = AppHelper.CloneRooms(seed.LaptopRooms, false);
                    }
                    else
                    {
                        store.Products = seed.Products;
                        store.Rooms = AppHelper.CloneRooms(seed.Rooms, false);
                    }
                    AppHelper.SyncActivePageRooms(store);
                    currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;
                    AppHelper.SaveStore(store);
                    RefreshAll();
                    dlg.Close();
                };

                Button btnResetAll = new Button
                {
                    Text = IsLaptopMode
                        ? T("Laptop Envanterini Sıfırla", "Reset Laptop Inventory")
                        : T("Genel Envanteri Sıfırla", "Reset General Inventory"),
                    Location = new Point(245, 398),
                    Size = new Size(175, 36),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColDangerBg,
                    ForeColor = ColDanger,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnResetAll.FlatAppearance.BorderSize = 0;
                btnResetAll.Click += (s, e) =>
                {
                    dlg.Close();
                    ResetAllData();
                };

                dlg.Controls.Add(btnRestoreInventory);
                dlg.Controls.Add(btnResetAll);
                dlg.ShowDialog(this);
            }
        }

        private void ApplyThemeAndLanguage()
        {
            this.Text = IsLaptopMode
                ? T("Laptop Envanteri — Oda & Seri No Yönetimi", "Laptop Inventory — Room & Serial Management")
                : T("Envanter & Oda Sayım Uygulaması", "Inventory & Room Counting Application");
            this.BackColor = ColBg;

            topBar.BackColor = ColCard;
            navBar.BackColor = ColCard;

            // KUTUCUKSUZ SADECE YAZI AYARLAR TUŞU
            lblTopLeftSettings.Text = T("Ayarlar", "Settings");
            lblTopLeftSettings.BackColor = ColCard;
            lblTopLeftSettings.ForeColor = ColTextDark;

            lblLogo.Text = T("Envanter Sayım", "Inventory Count");
            lblLogo.ForeColor = ColTextDark;

            // 2 Ayrı Envanter Geçiş Butonları
            btnModeGeneral.Text = T("Genel Envanter", "General Inventory");
            btnModeLaptop.Text = T("Laptop Envanteri", "Laptop Inventory");
            UpdateInventoryModeStyles();

            btnTabRooms.Text = T("Odalar", "Rooms");
            btnTabCatalog.Text = IsLaptopMode ? T("Laptop Havuzu", "Laptop Pool") : T("Ürün Havuzu", "Product Pool");
            btnTabSummary.Text = IsLaptopMode ? T("Laptop Özeti", "Laptop Summary") : T("Genel Özet", "Summary");
            btnTabCompare.Text = T("Ayları Karşılaştır", "Compare Months");
            lblInventoryBadge.ForeColor = ColSecondary;

            btnExportCsv.Text = IsLaptopMode ? T("Laptop Excel İndir", "Export Laptop Excel") : T("Excel İndir", "Export Excel");
            btnExportCsv.BackColor = ColSecondary;
            btnExportCsv.ForeColor = ColSecondaryFore;

            btnImportExcel.Text = IsLaptopMode ? T("Laptop Excel Yükle", "Import Laptop Excel") : T("Excel Yükle", "Import Excel");
            btnImportExcel.BackColor = ColSurfaceAlt;
            btnImportExcel.ForeColor = ColTextDark;
            btnImportExcel.FlatAppearance.BorderColor = ColBorder;

            // Monthly Page Bar
            pageBar.BackColor = ColBg;
            lblPagesPrefix.Text = IsLaptopMode ? T("LAPTOP SAYFALARI:", "LAPTOP PAGES:") : T("AYLIK SAYFALAR:", "MONTHLY PAGES:");
            lblPagesPrefix.ForeColor = ColTextMuted;
            pagesFlowPanel.BackColor = ColBg;
            pageRightControls.BackColor = ColBg;

            btnAddPage.Text = T("+ Yeni Sayfa Ekle", "+ Add New Page");
            btnAddPage.BackColor = ColPrimary;
            btnAddPage.ForeColor = ColPrimaryFore;

            btnRenamePage.Text = T("Yeniden Adl.", "Rename");
            btnRenamePage.BackColor = ColSurfaceAlt;
            btnRenamePage.ForeColor = ColTextDark;
            btnRenamePage.FlatAppearance.BorderColor = ColBorder;

            btnDeletePage.Text = T("Sil", "Del");
            btnDeletePage.BackColor = ColDangerBg;
            btnDeletePage.ForeColor = ColDanger;

            // Comparison Panel Theme & Texts
            comparePanel.BackColor = ColBg;
            compareTopBar.BackColor = ColCard;
            lblCompareTitle.Text = IsLaptopMode
                ? T("Laptop Envanteri — Aylık Karşılaştırma", "Laptop Inventory — Monthly Comparison")
                : T("Genel Envanter — Aylık Karşılaştırma", "General Inventory — Monthly Comparison");
            lblCompareTitle.ForeColor = ColTextDark;

            btnExportCompare.Text = T("Karşılaştırmayı Excel İndir", "Export Comparison Excel");
            btnExportCompare.BackColor = ColSecondary;
            btnExportCompare.ForeColor = ColSecondaryFore;

            lblCmp1.Text = T("1. Seçilen Sayfa / Ay:", "1st Selected Page / Month:");
            lblCmp1.ForeColor = ColTextMuted;
            cmbComparePage1.BackColor = ColInputBg;
            cmbComparePage1.ForeColor = ColTextDark;

            btnSwapCompare.BackColor = ColSurfaceAlt;
            btnSwapCompare.ForeColor = ColTextDark;
            btnSwapCompare.FlatAppearance.BorderColor = ColBorder;

            lblCmp2.Text = T("2. Seçilen Sayfa / Ay:", "2nd Selected Page / Month:");
            lblCmp2.ForeColor = ColTextMuted;
            cmbComparePage2.BackColor = ColInputBg;
            cmbComparePage2.ForeColor = ColTextDark;

            lblCmpStatus.Text = T("Durum Filtresi:", "Status Filter:");
            lblCmpStatus.ForeColor = ColTextMuted;
            cmbCompareStatus.BackColor = ColInputBg;
            cmbCompareStatus.ForeColor = ColTextDark;

            lblCmpSearch.Text = T("Ürün Ara:", "Search Item:");
            lblCmpSearch.ForeColor = ColTextMuted;
            txtCompareSearch.BackColor = ColInputBg;
            txtCompareSearch.ForeColor = ColTextDark;

            compareKpiPanel.BackColor = ColBg;
            lblCompareNotice.BackColor = ColPrimarySoft;
            lblCompareNotice.ForeColor = ColTextDark;

            dgvCompare.BackgroundColor = ColCard;
            dgvCompare.GridColor = ColBorder;
            dgvCompare.ColumnHeadersDefaultCellStyle.BackColor = ColSurfaceAlt;
            dgvCompare.ColumnHeadersDefaultCellStyle.ForeColor = ColTextDark;
            dgvCompare.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            dgvCompare.ColumnHeadersDefaultCellStyle.SelectionBackColor = ColSurfaceAlt;
            dgvCompare.ColumnHeadersDefaultCellStyle.SelectionForeColor = ColTextDark;
            dgvCompare.DefaultCellStyle.BackColor = ColCard;
            dgvCompare.DefaultCellStyle.ForeColor = ColTextDark;
            dgvCompare.DefaultCellStyle.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            dgvCompare.DefaultCellStyle.SelectionBackColor = ColPrimarySoft;
            dgvCompare.DefaultCellStyle.SelectionForeColor = ColTextDark;
            dgvCompare.AlternatingRowsDefaultCellStyle.BackColor = store.DarkMode ? Color.FromArgb(22, 22, 27) : Color.FromArgb(248, 248, 250);
            dgvCompare.AlternatingRowsDefaultCellStyle.ForeColor = ColTextDark;

            sidebarPanel.BackColor = ColCard;
            sidebarTop.BackColor = ColCard;
            lblRoomsHeader.Text = T("ODALAR / BÖLGELER", "ROOMS / LOCATIONS");
            lblRoomsHeader.ForeColor = ColTextMuted;

            btnAddRoom.Text = T("+ Yeni Oda Ekle", "+ Add New Room");
            btnAddRoom.BackColor = ColPrimary;
            btnAddRoom.ForeColor = ColPrimaryFore;

            lblRoomSearchHint.Text = T("Ara:", "Find:");
            lblRoomSearchHint.ForeColor = ColTextMuted;
            txtRoomSearch.BackColor = ColInputBg;
            txtRoomSearch.ForeColor = ColTextDark;
            roomsListPanel.BackColor = ColCard;

            mainArea.BackColor = ColBg;
            contentHeaderPanel.BackColor = ColCard;
            lblContentTitle.ForeColor = ColTextDark;
            lblContentStats.ForeColor = ColSecondary;

            btnEditRoom.Text = T("Odayı Düzenle", "Edit Room");
            btnEditRoom.BackColor = ColSurfaceAlt;
            btnEditRoom.ForeColor = ColTextDark;

            btnDeleteRoom.Text = T("Odayı Sil", "Delete Room");
            btnDeleteRoom.BackColor = ColDangerBg;
            btnDeleteRoom.ForeColor = ColDanger;

            btnPrimaryAction.BackColor = ColPrimary;
            btnPrimaryAction.ForeColor = ColPrimaryFore;

            lblProdSearch.Text = IsLaptopMode
                ? T("Laptop / Seri No Ara:", "Search Laptop / SN:")
                : T("Ürün Ara:", "Search Item:");
            lblProdSearch.ForeColor = ColTextMuted;
            txtProductSearch.BackColor = ColInputBg;
            txtProductSearch.ForeColor = ColTextDark;

            btnViewList.Text = T("☰ Dümdüz Liste", "☰ Flat List");
            btnViewGrid.Text = T("⊞ Kare Kare", "⊞ Square Grid");

            mainCardsPanel.BackColor = ColBg;

            LayoutTopBar();

            topBar.Invalidate();
            navBar.Invalidate();
            pageBar.Invalidate();
            sidebarPanel.Invalidate();
            contentHeaderPanel.Invalidate();
            compareTopBar.Invalidate();
        }

        private void UpdateInventoryModeStyles()
        {
            if (btnModeGeneral == null || btnModeLaptop == null) return;
            bool lap = IsLaptopMode;
            btnModeGeneral.BackColor = !lap ? ColPrimary : ColSurfaceAlt;
            btnModeGeneral.ForeColor = !lap ? ColPrimaryFore : ColTextMuted;
            btnModeGeneral.FlatAppearance.BorderColor = !lap ? ColPrimary : ColBorder;

            btnModeLaptop.BackColor = lap ? ColPrimary : ColSurfaceAlt;
            btnModeLaptop.ForeColor = lap ? ColPrimaryFore : ColTextMuted;
            btnModeLaptop.FlatAppearance.BorderColor = lap ? ColPrimary : ColBorder;
        }

        private void UpdateInventoryBadge()
        {
            if (lblInventoryBadge == null || store == null) return;
            var prods = store.CurrentProducts;
            var rooms = store.CurrentRooms;
            int totalQty = rooms.Sum(r => r.Items.Where(i => prods.Any(p => p.Id == i.ProductId)).Sum(i => i.Quantity));
            if (IsLaptopMode)
            {
                int totalSerials = rooms.Sum(r => r.Items.Where(i => prods.Any(p => p.Id == i.ProductId)).Sum(i => i.Serials != null ? i.Serials.Count : 0));
                lblInventoryBadge.Text = IsEN
                    ? $"LAPTOP INVENTORY  •  {prods.Count} Models  •  {totalQty} Qty  •  {totalSerials} Serials"
                    : $"LAPTOP ENVANTERİ  •  {prods.Count} Model  •  {totalQty} Adet  •  {totalSerials} Seri No";
            }
            else
            {
                lblInventoryBadge.Text = IsEN
                    ? $"GENERAL INVENTORY  •  {prods.Count} Products  •  {totalQty} Qty"
                    : $"GENEL ENVANTER  •  {prods.Count} Ürün  •  {totalQty} Adet";
            }
        }

        private void SwitchInventoryMode(string mode)
        {
            string normalized = string.Equals(mode, "laptop", StringComparison.OrdinalIgnoreCase) ? "laptop" : "general";
            if (string.Equals(store.ActiveInventoryType, normalized, StringComparison.OrdinalIgnoreCase)) return;

            AppHelper.SyncActivePageRooms(store);
            if (IsLaptopMode) laptopRoomId = currentRoomId;
            else generalRoomId = currentRoomId;

            store.ActiveInventoryType = normalized;
            currentRoomId = IsLaptopMode ? laptopRoomId : generalRoomId;
            if (string.IsNullOrEmpty(currentRoomId) || !store.CurrentRooms.Any(r => r.Id == currentRoomId))
                currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;

            selectedComparePage1Id = null;
            selectedComparePage2Id = null;
            txtProductSearch.Text = "";
            txtRoomSearch.Text = "";

            AppHelper.SaveStore(store);
            ApplyThemeAndLanguage();
            RefreshAll();
        }

        private void LayoutTopBar()
        {
            if (topBar == null || lblTopLeftSettings == null || lblLogoDivider == null || lblLogo == null) return;
            lblTopLeftSettings.Location = new Point(16, (topBar.Height - lblTopLeftSettings.Height) / 2);
            lblLogoDivider.Location = new Point(lblTopLeftSettings.Right + 10, (topBar.Height - lblLogoDivider.Height) / 2);
            lblLogo.Location = new Point(lblLogoDivider.Right + 10, (topBar.Height - lblLogo.Height) / 2);

            int swX = lblLogo.Right + 24;
            int swY = (topBar.Height - btnModeGeneral.Height) / 2;
            btnModeGeneral.Location = new Point(swX, swY);
            btnModeLaptop.Location = new Point(btnModeGeneral.Right + 8, swY);

            if (navBar != null && btnTabRooms != null)
            {
                int x = 16;
                int y = (navBar.Height - btnTabRooms.Height) / 2;
                btnTabRooms.Location = new Point(x, y); x += btnTabRooms.Width + 6;
                btnTabCatalog.Location = new Point(x, y); x += btnTabCatalog.Width + 6;
                btnTabSummary.Location = new Point(x, y); x += btnTabSummary.Width + 6;
                btnTabCompare.Location = new Point(x, y);
            }
        }

        private void LayoutContentHeader()
        {
            int w = contentHeaderPanel.Width;
            btnPrimaryAction.Location = new Point(w - btnPrimaryAction.Width - 16, 14);
            btnDeleteRoom.Location = new Point(btnPrimaryAction.Left - btnDeleteRoom.Width - 10, 19);
            btnEditRoom.Location = new Point(btnDeleteRoom.Left - btnEditRoom.Width - 8, 19);

            btnViewGrid.Location = new Point(w - btnViewGrid.Width - 16, 68);
            btnViewList.Location = new Point(btnViewGrid.Left - btnViewList.Width - 8, 68);
        }

        private Button CreateTabButton(string text, int x, int width)
        {
            Button btn = new Button
            {
                Text = text,
                Location = new Point(x, 12),
                Size = new Size(width, 40),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            return btn;
        }

        private void SwitchTab(string tab)
        {
            activeTab = tab;
            txtProductSearch.Text = "";
            RefreshAll();
        }

        private void SetViewMode(string mode)
        {
            store.ViewMode = mode;
            AppHelper.SaveStore(store);
            UpdateViewToggleStyle();
            RenderMainCards();
        }

        private void UpdateViewToggleStyle()
        {
            bool isList = store.ViewMode == "list";
            btnViewList.BackColor = isList ? ColPrimary : ColSurfaceAlt;
            btnViewList.ForeColor = isList ? ColPrimaryFore : ColTextDark;
            btnViewList.FlatAppearance.BorderColor = isList ? ColPrimary : ColBorder;

            btnViewGrid.BackColor = !isList ? ColPrimary : ColSurfaceAlt;
            btnViewGrid.ForeColor = !isList ? ColPrimaryFore : ColTextDark;
            btnViewGrid.FlatAppearance.BorderColor = !isList ? ColPrimary : ColBorder;
        }

        private void UpdateTabButtonStyles()
        {
            var tabs = new Dictionary<string, Button>
            {
                { "rooms", btnTabRooms },
                { "catalog", btnTabCatalog },
                { "summary", btnTabSummary },
                { "compare", btnTabCompare }
            };

            foreach (var kv in tabs)
            {
                bool active = kv.Key == activeTab;
                kv.Value.BackColor = active ? ColPrimary : ColSurfaceAlt;
                kv.Value.ForeColor = active ? ColPrimaryFore : ColTextMuted;
            }
        }

        public void RefreshAll()
        {
            AppHelper.EnsureCurrentMonthPage(store, null, false);
            UpdateInventoryModeStyles();
            UpdateInventoryBadge();
            UpdateTabButtonStyles();
            UpdateViewToggleStyle();
            RenderPageBar();

            bool isCompare = (activeTab == "compare");
            comparePanel.Visible = isCompare;
            contentHeaderPanel.Visible = !isCompare;
            mainCardsPanel.Visible = !isCompare;
            sidebarPanel.Visible = (activeTab == "rooms");

            if (isCompare)
            {
                RenderComparisonView();
                return;
            }

            if (activeTab == "rooms")
            {
                if (currentRoomId == null || !store.CurrentRooms.Any(r => r.Id == currentRoomId))
                    currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;

                if (IsLaptopMode) laptopRoomId = currentRoomId;
                else generalRoomId = currentRoomId;

                RenderRoomsSidebar();
            }

            RenderMainCards();
        }

        // =====================================================================
        // MONTHLY PAGES BAR & MANUAL PAGE MANAGEMENT
        // =====================================================================
        private void RenderPageBar()
        {
            pagesFlowPanel.SuspendLayout();
            foreach (Control c in pagesFlowPanel.Controls) c.Dispose();
            pagesFlowPanel.Controls.Clear();

            foreach (var page in store.CurrentPages)
            {
                bool isActive = (page.Id == store.CurrentActivePageId);
                string dispName = AppHelper.GetPageDisplayName(page, IsEN, IsLaptopMode);

                Button pill = new Button
                {
                    Text = isActive ? "● " + dispName : dispName,
                    AutoSize = true,
                    MinimumSize = new Size(120, 32),
                    Height = 32,
                    Padding = new Padding(10, 0, 10, 0),
                    Margin = new Padding(0, 1, 6, 0),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = isActive ? ColPrimary : ColSurfaceAlt,
                    ForeColor = isActive ? ColPrimaryFore : ColTextDark,
                    Font = new Font("Segoe UI", 8.6f, isActive ? FontStyle.Bold : FontStyle.Regular),
                    Cursor = Cursors.Hand
                };
                pill.FlatAppearance.BorderColor = isActive ? ColPrimary : ColBorder;
                pill.FlatAppearance.BorderSize = 1;

                string targetId = page.Id;
                pill.Click += (s, e) => SwitchToPage(targetId);
                pagesFlowPanel.Controls.Add(pill);
            }

            btnDeletePage.Enabled = store.CurrentPages.Count > 1;
            pagesFlowPanel.ResumeLayout();
        }

        private void SwitchToPage(string pageId)
        {
            if (store.CurrentActivePageId == pageId) return;
            AppHelper.SwitchActivePage(store, pageId);
            currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;
            AppHelper.SaveStore(store);
            RefreshAll();
        }

        private void OpenNewPageDialog()
        {
            using (Form dlg = new Form())
            {
                dlg.Text = T("Yeni Envanter Sayfası Ekle", "Add New Inventory Page");
                dlg.Size = new Size(460, 290);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = ColCard;
                dlg.ForeColor = ColTextDark;
                dlg.Font = new Font("Segoe UI", 9.5f);
                dlg.HandleCreated += (s, e) => AppHelper.ApplyWindowTitleBarTheme(dlg, store.DarkMode);

                Label lblName = new Label
                {
                    Text = IsLaptopMode
                        ? T("Sayfa Adı (Örn: Aralık 2026 Laptop Envanteri, Yıl Sonu) *", "Page Name (e.g. December 2026 Laptop Inventory) *")
                        : T("Sayfa Adı (Örn: Aralık 2026 Envanteri, Yıl Sonu Sayımı) *", "Page Name (e.g. December 2026 Inventory, Year-End Count) *"),
                    Location = new Point(20, 18),
                    Size = new Size(405, 22),
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    ForeColor = ColTextDark
                };

                TextBox txtName = new TextBox
                {
                    Location = new Point(20, 44),
                    Size = new Size(405, 30),
                    BackColor = ColInputBg,
                    ForeColor = ColTextDark,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Segoe UI", 10f)
                };

                Label lblMode = new Label
                {
                    Text = T("Başlangıç İçeriği:", "Initial Content:"),
                    Location = new Point(20, 88),
                    AutoSize = true,
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    ForeColor = ColTextDark
                };

                RadioButton rbCopyQty = new RadioButton
                {
                    Text = T("Mevcut sayfadaki odaları ve miktarları kopyala", "Copy rooms and quantities from current page"),
                    Location = new Point(22, 114),
                    Size = new Size(405, 24),
                    Checked = true,
                    ForeColor = ColTextDark
                };
                RadioButton rbCopyZero = new RadioButton
                {
                    Text = T("Odaları ve ürünleri kopyala, miktarları 0 başlat", "Copy rooms & items, start quantities at 0"),
                    Location = new Point(22, 140),
                    Size = new Size(405, 24),
                    ForeColor = ColTextDark
                };
                RadioButton rbEmpty = new RadioButton
                {
                    Text = T("Tamamen boş sayfa oluştur", "Create a completely empty page"),
                    Location = new Point(22, 166),
                    Size = new Size(405, 24),
                    ForeColor = ColTextDark
                };

                Button btnCreate = new Button
                {
                    Text = T("Sayfayı Oluştur", "Create Page"),
                    Location = new Point(245, 204),
                    Size = new Size(180, 38),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColPrimary,
                    ForeColor = ColPrimaryFore,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnCreate.FlatAppearance.BorderSize = 0;
                btnCreate.Click += (s, e) =>
                {
                    string name = (txtName.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(name))
                    {
                        MessageBox.Show(T("Lütfen bir sayfa adı girin.", "Please enter a page name."), T("Uyarı", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        txtName.Focus();
                        return;
                    }
                    string mode = rbCopyQty.Checked ? "copy_with_qty" : (rbCopyZero.Checked ? "copy_zero_qty" : "empty");
                    AppHelper.CreateManualPage(store, name, mode);
                    currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;
                    AppHelper.SaveStore(store);
                    RefreshAll();
                    dlg.DialogResult = DialogResult.OK;
                };

                Button btnCancel = new Button
                {
                    Text = T("İptal", "Cancel"),
                    Location = new Point(145, 204),
                    Size = new Size(92, 38),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColSurfaceAlt,
                    ForeColor = ColTextDark,
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnCancel.FlatAppearance.BorderSize = 0;
                btnCancel.Click += (s, e) => dlg.Close();

                dlg.Controls.AddRange(new Control[] { lblName, txtName, lblMode, rbCopyQty, rbCopyZero, rbEmpty, btnCancel, btnCreate });
                dlg.AcceptButton = btnCreate;
                dlg.ShowDialog(this);
            }
        }

        private void OpenRenamePageDialog()
        {
            var active = store.CurrentPages.FirstOrDefault(p => p.Id == store.CurrentActivePageId);
            if (active == null) return;

            using (Form dlg = new Form())
            {
                dlg.Text = T("Sayfa Adını Düzenle", "Rename Page");
                dlg.Size = new Size(420, 185);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = ColCard;
                dlg.ForeColor = ColTextDark;
                dlg.Font = new Font("Segoe UI", 9.5f);
                dlg.HandleCreated += (s, e) => AppHelper.ApplyWindowTitleBarTheme(dlg, store.DarkMode);

                Label lbl = new Label { Text = T("Yeni Sayfa Adı:", "New Page Name:"), Location = new Point(20, 18), AutoSize = true, Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = ColTextDark };
                TextBox txt = new TextBox
                {
                    Text = AppHelper.GetPageDisplayName(active, IsEN, IsLaptopMode),
                    Location = new Point(20, 44),
                    Size = new Size(364, 30),
                    BackColor = ColInputBg,
                    ForeColor = ColTextDark,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Segoe UI", 10f)
                };

                Button btnSave = new Button
                {
                    Text = T("Kaydet", "Save"),
                    Location = new Point(264, 92),
                    Size = new Size(120, 36),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColPrimary,
                    ForeColor = ColPrimaryFore,
                    Font = new Font("Segoe UI", 9.2f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnSave.FlatAppearance.BorderSize = 0;
                btnSave.Click += (s, e) =>
                {
                    string n = (txt.Text ?? "").Trim();
                    if (string.IsNullOrEmpty(n)) return;
                    active.Name = n;
                    AppHelper.SaveStore(store);
                    RefreshAll();
                    dlg.DialogResult = DialogResult.OK;
                };

                dlg.Controls.AddRange(new Control[] { lbl, txt, btnSave });
                dlg.AcceptButton = btnSave;
                dlg.ShowDialog(this);
            }
        }

        private void DeleteActivePage()
        {
            if (store.CurrentPages.Count <= 1) return;
            var active = store.CurrentPages.FirstOrDefault(p => p.Id == store.CurrentActivePageId);
            if (active == null) return;

            string name = AppHelper.GetPageDisplayName(active, IsEN, IsLaptopMode);
            var confirm = MessageBox.Show(
                T($"\"{name}\" sayfasını silmek istediğinize emin misiniz? (Diğer aylara ait sayfalar ve ürün kataloğu korunur)",
                  $"Delete page \"{name}\"? (Other monthly pages and product catalog are preserved)"),
                T("Sayfayı Sil", "Delete Page"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (confirm == DialogResult.Yes)
            {
                store.CurrentPages.Remove(active);
                var next = store.CurrentPages.Last();
                store.CurrentActivePageId = next.Id;
                store.CurrentRooms = next.Rooms;
                currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;
                AppHelper.SaveStore(store);
                RefreshAll();
            }
        }

        // =====================================================================
        // ITEM-BASED MONTHLY COMPARISON MODULE (AYLARI KARŞILAŞTIR)
        // =====================================================================
        private void RenderComparisonView()
        {
            AppHelper.SyncActivePageRooms(store);
            suppressCompareEvents = true;

            var pages = store.CurrentPages;
            cmbComparePage1.Items.Clear();
            cmbComparePage2.Items.Clear();
            foreach (var p in pages)
            {
                string lbl = AppHelper.GetPageDisplayName(p, IsEN, IsLaptopMode);
                cmbComparePage1.Items.Add(lbl);
                cmbComparePage2.Items.Add(lbl);
            }

            if (pages.Count > 0)
            {
                if (string.IsNullOrEmpty(selectedComparePage2Id) || !pages.Any(p => p.Id == selectedComparePage2Id))
                    selectedComparePage2Id = store.CurrentActivePageId;

                if (string.IsNullOrEmpty(selectedComparePage1Id) || !pages.Any(p => p.Id == selectedComparePage1Id))
                {
                    var other = pages.LastOrDefault(p => p.Id != selectedComparePage2Id);
                    selectedComparePage1Id = other != null ? other.Id : pages[0].Id;
                }

                int idx1 = pages.FindIndex(p => p.Id == selectedComparePage1Id);
                int idx2 = pages.FindIndex(p => p.Id == selectedComparePage2Id);
                cmbComparePage1.SelectedIndex = Math.Max(0, idx1);
                cmbComparePage2.SelectedIndex = Math.Max(0, idx2);
            }

            int prevStatusIdx = cmbCompareStatus.SelectedIndex;
            cmbCompareStatus.Items.Clear();
            cmbCompareStatus.Items.AddRange(new object[]
            {
                T("Tümü", "All"),
                T("Artış", "Increase"),
                T("Azalış", "Decrease"),
                T("Yeni Ürün", "New Item"),
                T("Sabit", "Unchanged")
            });
            cmbCompareStatus.SelectedIndex = (prevStatusIdx >= 0 && prevStatusIdx < 5) ? prevStatusIdx : 0;

            lblCompareNotice.Visible = pages.Count < 2;
            lblCompareNotice.Text = T(
                "Bilgi: Şu an 1 envanter sayfası bulunuyor. İki farklı ayı karşılaştırmak için yukarıdaki '+ Yeni Sayfa Ekle' butonuyla yeni bir sayfa oluşturabilirsiniz.",
                "Tip: You currently have 1 inventory page. Click '+ Add New Page' above to create another month/page for comparison.");

            suppressCompareEvents = false;
            RenderComparisonTable();
        }

        private void RenderComparisonTable()
        {
            var pages = store.CurrentPages;
            if (pages.Count == 0) return;

            var page1 = pages.FirstOrDefault(p => p.Id == selectedComparePage1Id) ?? pages[0];
            var page2 = pages.FirstOrDefault(p => p.Id == selectedComparePage2Id) ?? pages[pages.Count - 1];

            string p1Name = AppHelper.GetPageDisplayName(page1, IsEN, IsLaptopMode);
            string p2Name = AppHelper.GetPageDisplayName(page2, IsEN, IsLaptopMode);

            dgvCompare.Columns["ColProduct"].HeaderText = IsLaptopMode ? T("Laptop Modeli", "Laptop Model") : T("Ürün Adı", "Product Name");
            dgvCompare.Columns["ColQty1"].HeaderText = IsEN ? $"{p1Name} Qty" : $"{p1Name} Miktarı";
            dgvCompare.Columns["ColQty2"].HeaderText = IsEN ? $"{p2Name} Qty" : $"{p2Name} Miktarı";
            dgvCompare.Columns["ColDiff"].HeaderText = T("Fark (+/-)", "Diff (+/-)");
            dgvCompare.Columns["ColStatus"].HeaderText = T("Durum", "Status");

            var allRows = AppHelper.BuildComparison(store, page1, page2);

            // KPI Kartlarını güncelle
            int incCount = allRows.Count(x => x.StatusCode == "increase");
            int decCount = allRows.Count(x => x.StatusCode == "decrease");
            int newCount = allRows.Count(x => x.StatusCode == "new");
            int sameCount = allRows.Count(x => x.StatusCode == "same");
            int netDiff = allRows.Sum(x => x.Diff);

            compareKpiPanel.SuspendLayout();
            foreach (Control c in compareKpiPanel.Controls) c.Dispose();
            compareKpiPanel.Controls.Clear();
            compareKpiPanel.Controls.Add(CreateCompareKpiChip(T("Toplam Ürün", "Total Items"), allRows.Count.ToString(), ColSurfaceAlt, ColTextDark));
            compareKpiPanel.Controls.Add(CreateCompareKpiChip(T("Artış", "Increase"), incCount.ToString(), ColSuccessBg, ColSuccess));
            compareKpiPanel.Controls.Add(CreateCompareKpiChip(T("Azalış", "Decrease"), decCount.ToString(), ColDangerBg, ColDanger));
            compareKpiPanel.Controls.Add(CreateCompareKpiChip(T("Yeni Ürün", "New Item"), newCount.ToString(), ColSuccessBg, ColSuccess));
            compareKpiPanel.Controls.Add(CreateCompareKpiChip(T("Sabit", "Unchanged"), sameCount.ToString(), ColSurfaceAlt, ColTextMuted));
            compareKpiPanel.Controls.Add(CreateCompareKpiChip(
                T("Net Fark", "Net Diff"),
                netDiff > 0 ? "+" + netDiff : netDiff.ToString(),
                netDiff > 0 ? ColSuccessBg : (netDiff < 0 ? ColDangerBg : ColSurfaceAlt),
                netDiff > 0 ? ColSuccess : (netDiff < 0 ? ColDanger : ColTextDark)));
            compareKpiPanel.ResumeLayout();

            // Filtre uygula (Arama + Durum)
            string q = (txtCompareSearch.Text ?? "").Trim().ToLowerInvariant();
            string statusFilter = "all";
            if (cmbCompareStatus.SelectedIndex == 1) statusFilter = "increase";
            else if (cmbCompareStatus.SelectedIndex == 2) statusFilter = "decrease";
            else if (cmbCompareStatus.SelectedIndex == 3) statusFilter = "new";
            else if (cmbCompareStatus.SelectedIndex == 4) statusFilter = "same";

            var filtered = allRows.Where(x =>
                (statusFilter == "all" || x.StatusCode == statusFilter) &&
                (string.IsNullOrEmpty(q) ||
                 x.ProductName.ToLowerInvariant().Contains(q) ||
                 L(x.ProductName).ToLowerInvariant().Contains(q))
            ).ToList();

            lastComparisonRows = filtered;

            dgvCompare.Rows.Clear();
            foreach (var item in filtered)
            {
                string diffText = item.Diff > 0 ? "+" + item.Diff : item.Diff.ToString();
                string statusText = AppHelper.GetComparisonStatusLabel(item.StatusCode, IsEN);

                int rowIdx = dgvCompare.Rows.Add(
                    L(item.ProductName),
                    item.Qty1,
                    item.Qty2,
                    diffText,
                    statusText);

                var row = dgvCompare.Rows[rowIdx];
                row.Cells["ColProduct"].Style.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                row.Cells["ColDiff"].Style.Font = new Font("Segoe UI", 10f, FontStyle.Bold);
                row.Cells["ColStatus"].Style.Font = new Font("Segoe UI", 9f, FontStyle.Bold);

                if (item.Diff > 0)
                {
                    row.Cells["ColDiff"].Style.ForeColor = ColSuccess;
                    row.Cells["ColDiff"].Style.BackColor = ColSuccessBg;
                    row.Cells["ColDiff"].Style.SelectionForeColor = ColSuccess;
                    row.Cells["ColDiff"].Style.SelectionBackColor = ColSuccessBg;

                    row.Cells["ColStatus"].Style.ForeColor = ColSuccess;
                    row.Cells["ColStatus"].Style.BackColor = ColSuccessBg;
                    row.Cells["ColStatus"].Style.SelectionForeColor = ColSuccess;
                    row.Cells["ColStatus"].Style.SelectionBackColor = ColSuccessBg;
                }
                else if (item.Diff < 0)
                {
                    row.Cells["ColDiff"].Style.ForeColor = ColDanger;
                    row.Cells["ColDiff"].Style.BackColor = ColDangerBg;
                    row.Cells["ColDiff"].Style.SelectionForeColor = ColDanger;
                    row.Cells["ColDiff"].Style.SelectionBackColor = ColDangerBg;

                    row.Cells["ColStatus"].Style.ForeColor = ColDanger;
                    row.Cells["ColStatus"].Style.BackColor = ColDangerBg;
                    row.Cells["ColStatus"].Style.SelectionForeColor = ColDanger;
                    row.Cells["ColStatus"].Style.SelectionBackColor = ColDangerBg;
                }
                else
                {
                    row.Cells["ColDiff"].Style.ForeColor = ColTextMuted;
                    row.Cells["ColStatus"].Style.ForeColor = ColTextMuted;
                }
            }
            dgvCompare.ClearSelection();
        }

        private Panel CreateCompareKpiChip(string title, string value, Color bg, Color fg)
        {
            Panel p = new Panel
            {
                Size = new Size(150, 44),
                BackColor = bg,
                Margin = new Padding(4, 0, 6, 0)
            };
            p.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(ColBorder, 1))
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
            };

            Label lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                ForeColor = ColTextMuted,
                Location = new Point(10, 4),
                AutoSize = true
            };
            Label lblVal = new Label
            {
                Text = value,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = fg,
                Location = new Point(10, 19),
                AutoSize = true
            };
            p.Controls.Add(lblTitle);
            p.Controls.Add(lblVal);
            return p;
        }

        private void ExportComparisonToExcel()
        {
            var pages = store.CurrentPages;
            if (pages.Count == 0) return;
            var page1 = pages.FirstOrDefault(p => p.Id == selectedComparePage1Id) ?? pages[0];
            var page2 = pages.FirstOrDefault(p => p.Id == selectedComparePage2Id) ?? pages[pages.Count - 1];
            string p1Name = AppHelper.GetPageDisplayName(page1, IsEN, IsLaptopMode);
            string p2Name = AppHelper.GetPageDisplayName(page2, IsEN, IsLaptopMode);

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = T("Karşılaştırma Raporunu Excel Kaydet", "Save Comparison Report to Excel");
                sfd.Filter = "Excel Workbook (*.xlsx)|*.xlsx";
                sfd.FileName = (IsLaptopMode ? "Laptop_Karsilastirma_" : "Karsilastirma_") + $"{DateTime.Now:yyyy-MM-dd}.xlsx";

                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        ExcelHelper.ExportComparisonToXlsx(store, p1Name, p2Name, lastComparisonRows, sfd.FileName);
                        MessageBox.Show(
                            T("Karşılaştırma raporu Excel (.xlsx) olarak kaydedildi!", "Comparison report exported to Excel (.xlsx)!"),
                            T("Tamam", "Done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ex.Message, T("Hata", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        // =====================================================================
        // LEFT SIDEBAR: ROOMS LIST
        // =====================================================================
        private void RenderRoomsSidebar()
        {
            roomsListPanel.SuspendLayout();
            foreach (Control c in roomsListPanel.Controls) c.Dispose();
            roomsListPanel.Controls.Clear();

            string q = (txtRoomSearch.Text ?? "").Trim().ToLowerInvariant();
            var filtered = store.CurrentRooms.Where(r =>
                r.Name.ToLowerInvariant().Contains(q) ||
                (!string.IsNullOrEmpty(r.Note) && L(r.Note).ToLowerInvariant().Contains(q))
            ).ToList();

            foreach (var room in filtered)
            {
                bool isSelected = (room.Id == currentRoomId);
                int validVariety = room.Items.Count(i => store.CurrentProducts.Any(p => p.Id == i.ProductId));
                int totalQty = room.Items.Where(i => store.CurrentProducts.Any(p => p.Id == i.ProductId)).Sum(i => i.Quantity);
                int totalSerials = IsLaptopMode
                    ? room.Items.Where(i => store.CurrentProducts.Any(p => p.Id == i.ProductId)).Sum(i => i.Serials != null ? i.Serials.Count : 0)
                    : 0;

                Panel card = new Panel
                {
                    Size = new Size(252, 72),
                    BackColor = isSelected ? ColPrimarySoft : ColBg,
                    Margin = new Padding(4, 3, 4, 3),
                    Cursor = Cursors.Hand
                };
                card.Paint += (s, e) =>
                {
                    Color borderCol = isSelected ? ColPrimary : ColBorder;
                    int bw = isSelected ? 2 : 1;
                    using (Pen p = new Pen(borderCol, bw))
                        e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
                };

                Label lblName = new Label
                {
                    Text = room.Name,
                    Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                    ForeColor = ColTextDark,
                    Location = new Point(10, 8),
                    Size = new Size(230, 22),
                    AutoEllipsis = true,
                    Cursor = Cursors.Hand
                };

                Label lblNote = new Label
                {
                    Text = string.IsNullOrEmpty(room.Note) ? T("Oda Envanteri", "Room Inventory") : L(room.Note),
                    Font = new Font("Segoe UI", 8f, FontStyle.Regular),
                    ForeColor = ColTextMuted,
                    Location = new Point(10, 29),
                    Size = new Size(230, 16),
                    AutoEllipsis = true,
                    Cursor = Cursors.Hand
                };

                Label lblCounts = new Label
                {
                    Text = IsLaptopMode
                        ? (IsEN ? $"{validVariety} Models  •  {totalQty} Qty  •  {totalSerials} SN" : $"{validVariety} Model  •  {totalQty} Adet  •  {totalSerials} Seri")
                        : (IsEN ? $"{validVariety} Items  •  Total {totalQty}" : $"{validVariety} Çeşit Ürün  •  Toplam {totalQty} Adet"),
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    ForeColor = ColSecondary,
                    Location = new Point(10, 47),
                    AutoSize = true,
                    Cursor = Cursors.Hand
                };

                EventHandler selectRoomHandler = (s, e) =>
                {
                    currentRoomId = room.Id;
                    RenderRoomsSidebar();
                    RenderMainCards();
                };

                card.Click += selectRoomHandler;
                lblName.Click += selectRoomHandler;
                lblNote.Click += selectRoomHandler;
                lblCounts.Click += selectRoomHandler;

                card.Controls.Add(lblName);
                card.Controls.Add(lblNote);
                card.Controls.Add(lblCounts);

                roomsListPanel.Controls.Add(card);
            }

            roomsListPanel.ResumeLayout();
        }

        // =====================================================================
        // MAIN CARDS AREA
        // =====================================================================
        private void RenderMainCards()
        {
            mainCardsPanel.SuspendLayout();
            foreach (Control c in mainCardsPanel.Controls) c.Dispose();
            mainCardsPanel.Controls.Clear();

            bool isList = (store.ViewMode == "list");
            mainCardsPanel.FlowDirection = isList ? FlowDirection.TopDown : FlowDirection.LeftToRight;
            mainCardsPanel.WrapContents = !isList;

            string query = (txtProductSearch.Text ?? "").Trim().ToLowerInvariant();

            if (activeTab == "rooms")
            {
                var room = store.CurrentRooms.FirstOrDefault(r => r.Id == currentRoomId);
                if (room == null)
                {
                    lblContentTitle.Text = T("Henüz Oda Seçilmedi", "No Room Selected");
                    lblContentStats.Text = T("Sol menüden yeni bir oda ekleyin veya seçin.", "Add or select a room from the left sidebar.");
                    btnEditRoom.Visible = false;
                    btnDeleteRoom.Visible = false;
                    btnPrimaryAction.Visible = false;
                    mainCardsPanel.ResumeLayout();
                    return;
                }

                btnEditRoom.Visible = true;
                btnDeleteRoom.Visible = true;
                btnPrimaryAction.Visible = true;
                btnPrimaryAction.Text = IsLaptopMode ? T("+ Odaya Laptop Ekle", "+ Add Laptop to Room") : T("+ Odaya Ürün Ekle", "+ Add Item to Room");

                UpdateCurrentRoomHeaderStats(room);

                var roomProducts = room.Items
                    .Select(entry => new
                    {
                        Product = store.CurrentProducts.FirstOrDefault(p => p.Id == entry.ProductId),
                        Entry = entry
                    })
                    .Where(x => x.Product != null && (
                        x.Product.Name.ToLowerInvariant().Contains(query) ||
                        L(x.Product.Name).ToLowerInvariant().Contains(query) ||
                        (IsLaptopMode && x.Entry.Serials != null && x.Entry.Serials.Any(sr =>
                            (sr.SerialNo ?? "").ToLowerInvariant().Contains(query) ||
                            L(sr.Status ?? "").ToLowerInvariant().Contains(query)))
                    ))
                    .ToList();

                if (roomProducts.Count == 0)
                {
                    mainCardsPanel.Controls.Add(CreateEmptyStatePanel(
                        IsLaptopMode ? T("Bu Odada Laptop Bulunamadı", "No Laptops Found in This Room") : T("Bu Odada Ürün Bulunamadı", "No Items Found in This Room"),
                        IsLaptopMode
                            ? T("Sağ üstteki '+ Odaya Laptop Ekle' butonuna tıklayarak laptop ekleyebilirsiniz.", "Click '+ Add Laptop to Room' at the top right to add laptops.")
                            : T("Sağ üstteki '+ Odaya Ürün Ekle' butonuna tıklayarak ürün ekleyebilirsiniz.", "Click '+ Add Item to Room' at the top right to add products.")
                    ));
                }
                else
                {
                    int listWidth = Math.Max(520, mainCardsPanel.ClientSize.Width - 28);
                    foreach (var item in roomProducts)
                    {
                        Control card = isList
                            ? CreateRoomProductListCard(room, item.Product, item.Entry.Quantity, listWidth)
                            : CreateRoomProductGridCard(room, item.Product, item.Entry.Quantity);
                        mainCardsPanel.Controls.Add(card);
                    }
                }
            }
            else if (activeTab == "catalog")
            {
                btnEditRoom.Visible = false;
                btnDeleteRoom.Visible = false;
                btnPrimaryAction.Visible = true;
                btnPrimaryAction.Text = IsLaptopMode ? T("+ Yeni Laptop Modeli", "+ New Laptop Model") : T("+ Havuza Ürün Ekle", "+ New Catalog Item");

                lblContentTitle.Text = IsLaptopMode
                    ? T("Laptop Envanteri — Model Havuzu", "Laptop Inventory — Model Pool")
                    : T("Genel Ürün Havuzu (Katalog)", "Global Product Pool (Catalog)");
                lblContentStats.Text = IsLaptopMode
                    ? (IsEN ? $"Total {store.CurrentProducts.Count} Registered Laptop Models" : $"Toplam {store.CurrentProducts.Count} Kayıtlı Laptop Modeli")
                    : (IsEN ? $"Total {store.CurrentProducts.Count} Registered Products" : $"Toplam {store.CurrentProducts.Count} Kayıtlı Ürün Çeşidi");

                var products = store.CurrentProducts
                    .Where(p =>
                        p.Name.ToLowerInvariant().Contains(query) ||
                        L(p.Name).ToLowerInvariant().Contains(query) ||
                        (IsLaptopMode && store.CurrentRooms.Any(r => r.GetSerials(p.Id).Any(sr =>
                            (sr.SerialNo ?? "").ToLowerInvariant().Contains(query) ||
                            L(sr.Status ?? "").ToLowerInvariant().Contains(query)))))
                    .ToList();

                int listWidth = Math.Max(520, mainCardsPanel.ClientSize.Width - 28);
                foreach (var prod in products)
                {
                    Control card = isList
                        ? CreateCatalogSummaryCardList(prod, listWidth, true)
                        : CreateCatalogSummaryCardGrid(prod, true);
                    mainCardsPanel.Controls.Add(card);
                }
            }
            else if (activeTab == "summary")
            {
                btnEditRoom.Visible = false;
                btnDeleteRoom.Visible = false;
                btnPrimaryAction.Visible = false;

                int totalSayim = store.CurrentRooms.Sum(r => r.Items.Where(i => store.CurrentProducts.Any(p => p.Id == i.ProductId)).Sum(i => i.Quantity));
                if (IsLaptopMode)
                {
                    int totalSerials = store.CurrentRooms.Sum(r => r.Items.Where(i => store.CurrentProducts.Any(p => p.Id == i.ProductId)).Sum(i => i.Serials != null ? i.Serials.Count : 0));
                    lblContentTitle.Text = T("Laptop Envanteri — Özet & Seri No Dağılımı", "Laptop Inventory — Summary & Serial Breakdown");
                    lblContentStats.Text = IsEN
                        ? $"{store.CurrentRooms.Count} Rooms  •  {store.CurrentProducts.Count} Laptop Models  •  Total: {totalSayim}  •  Registered Serials: {totalSerials}"
                        : $"{store.CurrentRooms.Count} Oda  •  {store.CurrentProducts.Count} Laptop Modeli  •  Toplam: {totalSayim} Adet  •  Kayıtlı Seri No: {totalSerials}";
                }
                else
                {
                    lblContentTitle.Text = T("Genel Özet & Oda Dağılım Raporu", "Global Summary & Room Breakdown");
                    lblContentStats.Text = IsEN
                        ? $"{store.CurrentRooms.Count} Rooms  •  {store.CurrentProducts.Count} Products  •  Grand Total: {totalSayim}"
                        : $"{store.CurrentRooms.Count} Oda  •  {store.CurrentProducts.Count} Ürün Çeşidi  •  Genel Toplam: {totalSayim} Adet";
                }

                var products = store.CurrentProducts
                    .Where(p =>
                        p.Name.ToLowerInvariant().Contains(query) ||
                        L(p.Name).ToLowerInvariant().Contains(query) ||
                        (IsLaptopMode && store.CurrentRooms.Any(r => r.GetSerials(p.Id).Any(sr =>
                            (sr.SerialNo ?? "").ToLowerInvariant().Contains(query) ||
                            L(sr.Status ?? "").ToLowerInvariant().Contains(query)))))
                    .ToList();

                int listWidth = Math.Max(520, mainCardsPanel.ClientSize.Width - 28);
                foreach (var prod in products)
                {
                    Control card = isList
                        ? CreateCatalogSummaryCardList(prod, listWidth, false)
                        : CreateCatalogSummaryCardGrid(prod, false);
                    mainCardsPanel.Controls.Add(card);
                }
            }

            mainCardsPanel.ResumeLayout();
        }

        private void UpdateCurrentRoomHeaderStats(RoomData room)
        {
            if (room == null) return;
            string noteDisplay = L(room.Note);
            lblContentTitle.Text = room.Name + (string.IsNullOrEmpty(noteDisplay) ? "" : $" ({noteDisplay})");
            int variety = room.Items.Count(i => store.CurrentProducts.Any(p => p.Id == i.ProductId));
            int total = room.Items.Where(i => store.CurrentProducts.Any(p => p.Id == i.ProductId)).Sum(i => i.Quantity);
            if (IsLaptopMode)
            {
                int totalSerials = room.Items.Where(i => store.CurrentProducts.Any(p => p.Id == i.ProductId)).Sum(i => i.Serials != null ? i.Serials.Count : 0);
                lblContentStats.Text = IsEN
                    ? $"{variety} Laptop Models  •  Total {total} Counted  •  {totalSerials} Serials"
                    : $"{variety} Laptop Modeli  •  Toplam {total} Adet  •  {totalSerials} Kayıtlı Seri No";
            }
            else
            {
                lblContentStats.Text = IsEN
                    ? $"{variety} Product Types  •  Total {total} Counted"
                    : $"{variety} Çeşit Ürün  •  Toplam {total} Adet Sayıldı";
            }
            UpdateInventoryBadge();
        }

        private void AdjustListCardWidths()
        {
            if (store.ViewMode != "list") return;
            int targetWidth = Math.Max(520, mainCardsPanel.ClientSize.Width - 28);
            foreach (Control c in mainCardsPanel.Controls)
            {
                if (c.Tag as string == "list-card")
                {
                    c.Width = targetWidth;
                }
            }
        }

        // =====================================================================
        // VIEW 1: FLAT LIST CARD (SERIAL TABLE ONLY FOR LAPTOPS)
        // =====================================================================
        private Control CreateRoomProductListCard(RoomData room, ProductItem product, int quantity, int width)
        {
            var serials = room.GetSerials(product.Id);
            int serialCount = serials.Count;
            bool isLaptop = IsLaptopMode;

            Panel card = new Panel
            {
                Tag = "list-card",
                Size = new Size(width, (isLaptop && serialCount > 0) ? 96 : 84),
                BackColor = ColCard,
                Margin = new Padding(2, 4, 2, 4)
            };
            card.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
            };

            PictureBox pic = CreateProductPictureBox(product, new Size(64, 64), new Point(10, 10));
            card.Controls.Add(pic);

            Label lblName = new Label
            {
                Text = L(product.Name),
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(84, 10),
                Size = new Size(width - 330, 24),
                AutoEllipsis = true
            };
            card.Controls.Add(lblName);

            int btnY = 42;
            if (isLaptop && serialCount > 0)
            {
                string preview = string.Join("  |  ", serials.Take(4).Select((sr, i) => $"#{i + 1} {sr.SerialNo} ({L(sr.Status)})"));
                Label lblSerialPreview = new Label
                {
                    Text = preview,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    ForeColor = ColSecondary,
                    Location = new Point(84, 34),
                    Size = new Size(width - 310, 18),
                    AutoEllipsis = true,
                    Cursor = Cursors.Hand
                };
                lblSerialPreview.Click += (s, e) => OpenLaptopSerialTableDialog(room, product);
                card.Controls.Add(lblSerialPreview);
                btnY = 58;
            }

            int nextBtnX = 84;

            if (isLaptop)
            {
                Button btnSerialTable = new Button
                {
                    Text = serialCount > 0
                        ? T($"Seri No Tablosu ({serialCount})", $"Serial No Table ({serialCount})")
                        : T("Seri No Tablosu", "Serial No Table"),
                    Location = new Point(nextBtnX, btnY),
                    Size = new Size(155, 28),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = serialCount > 0 ? ColSecondary : ColPrimarySoft,
                    ForeColor = serialCount > 0 ? ColSecondaryFore : ColTextDark,
                    Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnSerialTable.FlatAppearance.BorderSize = 0;
                btnSerialTable.Click += (s, e) => OpenLaptopSerialTableDialog(room, product);
                card.Controls.Add(btnSerialTable);
                nextBtnX += 162;
            }

            Button btnEditProd = new Button
            {
                Text = T("Düzenle", "Edit"),
                Location = new Point(nextBtnX, btnY),
                Size = new Size(80, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColSurfaceAlt,
                ForeColor = ColTextDark,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnEditProd.FlatAppearance.BorderSize = 0;
            btnEditProd.Click += (s, e) => OpenProductEditDialog(product);

            Button btnRemoveFromRoom = new Button
            {
                Text = T("Kaldır", "Remove"),
                Location = new Point(nextBtnX + 86, btnY),
                Size = new Size(76, 28),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColDangerBg,
                ForeColor = ColDanger,
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnRemoveFromRoom.FlatAppearance.BorderSize = 0;
            btnRemoveFromRoom.Click += (s, e) => RemoveProductFromCurrentRoom(room, product);

            Panel qtyControlBox = CreateQuantityControlBar(room, product, quantity, new Point(width - 196, (card.Height - 42) / 2));

            card.Resize += (s, e) =>
            {
                lblName.Width = Math.Max(150, card.Width - 310);
                qtyControlBox.Location = new Point(card.Width - 196, (card.Height - 42) / 2);
            };

            card.Controls.Add(btnEditProd);
            card.Controls.Add(btnRemoveFromRoom);
            card.Controls.Add(qtyControlBox);

            return card;
        }

        // =====================================================================
        // VIEW 2: SQUARE GRID CARD (SERIAL TABLE ONLY FOR LAPTOPS)
        // =====================================================================
        private Control CreateRoomProductGridCard(RoomData room, ProductItem product, int quantity)
        {
            var serials = room.GetSerials(product.Id);
            int serialCount = serials.Count;
            bool isLaptop = IsLaptopMode;

            Panel card = new Panel
            {
                Size = new Size(220, isLaptop ? 304 : 272),
                BackColor = ColCard,
                Margin = new Padding(6)
            };
            card.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
            };

            PictureBox pic = CreateProductPictureBox(product, new Size(200, 140), new Point(10, 10));
            card.Controls.Add(pic);

            Label lblName = new Label
            {
                Text = L(product.Name),
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(10, 155),
                Size = new Size(200, 24),
                AutoEllipsis = true
            };
            card.Controls.Add(lblName);

            int actionRowY = 184;

            if (isLaptop)
            {
                Button btnSerialTable = new Button
                {
                    Text = serialCount > 0
                        ? T($"Seri No Tablosu ({serialCount})", $"Serial No Table ({serialCount})")
                        : T("Seri No Tablosu", "Serial No Table"),
                    Location = new Point(10, 182),
                    Size = new Size(200, 28),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = serialCount > 0 ? ColSecondary : ColPrimarySoft,
                    ForeColor = serialCount > 0 ? ColSecondaryFore : ColTextDark,
                    Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnSerialTable.FlatAppearance.BorderSize = 0;
                btnSerialTable.Click += (s, e) => OpenLaptopSerialTableDialog(room, product);
                card.Controls.Add(btnSerialTable);
                actionRowY = 215;
            }

            Button btnEdit = new Button
            {
                Text = T("Düzenle", "Edit"),
                Location = new Point(10, actionRowY),
                Size = new Size(97, 25),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColSurfaceAlt,
                ForeColor = ColTextDark,
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnEdit.FlatAppearance.BorderSize = 0;
            btnEdit.Click += (s, e) => OpenProductEditDialog(product);

            Button btnDel = new Button
            {
                Text = T("Kaldır", "Remove"),
                Location = new Point(113, actionRowY),
                Size = new Size(97, 25),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColDangerBg,
                ForeColor = ColDanger,
                Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnDel.FlatAppearance.BorderSize = 0;
            btnDel.Click += (s, e) => RemoveProductFromCurrentRoom(room, product);

            Panel qtyBar = CreateQuantityControlBar(room, product, quantity, new Point(20, actionRowY + 33));

            card.Controls.Add(btnEdit);
            card.Controls.Add(btnDel);
            card.Controls.Add(qtyBar);

            return card;
        }

        // =====================================================================
        // QUANTITY CONTROL BAR: [ - ] [ INPUT ] [ + ]
        // =====================================================================
        private Panel CreateQuantityControlBar(RoomData room, ProductItem product, int initialQty, Point location)
        {
            Panel box = new Panel
            {
                Location = location,
                Size = new Size(180, 42),
                BackColor = ColInputBg
            };
            box.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawRectangle(p, 0, 0, box.Width - 1, box.Height - 1);
            };

            Button btnMinus = new Button
            {
                Text = "−",
                Location = new Point(4, 4),
                Size = new Size(42, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColSurfaceAlt,
                ForeColor = ColTextDark,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnMinus.FlatAppearance.BorderColor = ColBorder;

            TextBox txtQty = new TextBox
            {
                Text = initialQty.ToString(),
                Location = new Point(51, 7),
                Size = new Size(78, 28),
                TextAlign = HorizontalAlignment.Center,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                BackColor = ColCard,
                ForeColor = ColTextDark,
                BorderStyle = BorderStyle.FixedSingle
            };

            Button btnPlus = new Button
            {
                Text = "+",
                Location = new Point(134, 4),
                Size = new Size(42, 34),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColPrimary,
                ForeColor = ColPrimaryFore,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnPlus.FlatAppearance.BorderSize = 0;

            bool suppressTextEvent = false;

            txtQty.KeyPress += (s, e) =>
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                    e.Handled = true;
            };

            txtQty.TextChanged += (s, e) =>
            {
                if (suppressTextEvent) return;
                int parsed = 0;
                if (!string.IsNullOrWhiteSpace(txtQty.Text))
                    int.TryParse(txtQty.Text.Trim(), out parsed);
                if (parsed < 0) parsed = 0;

                room.SetQuantity(product.Id, parsed);
                AppHelper.SaveStore(store);
                UpdateCurrentRoomHeaderStats(room);
                RenderRoomsSidebar();
            };

            txtQty.Leave += (s, e) =>
            {
                if (string.IsNullOrWhiteSpace(txtQty.Text))
                {
                    suppressTextEvent = true;
                    txtQty.Text = room.GetQuantity(product.Id).ToString();
                    suppressTextEvent = false;
                }
            };

            btnMinus.Click += (s, e) =>
            {
                int current = room.GetQuantity(product.Id);
                int next = Math.Max(0, current - 1);
                room.SetQuantity(product.Id, next);
                suppressTextEvent = true;
                txtQty.Text = next.ToString();
                suppressTextEvent = false;
                AppHelper.SaveStore(store);
                UpdateCurrentRoomHeaderStats(room);
                RenderRoomsSidebar();
            };

            btnPlus.Click += (s, e) =>
            {
                int current = room.GetQuantity(product.Id);
                int next = current + 1;
                room.SetQuantity(product.Id, next);
                suppressTextEvent = true;
                txtQty.Text = next.ToString();
                suppressTextEvent = false;
                AppHelper.SaveStore(store);
                UpdateCurrentRoomHeaderStats(room);
                RenderRoomsSidebar();
            };

            box.Controls.Add(btnMinus);
            box.Controls.Add(txtQty);
            box.Controls.Add(btnPlus);
            return box;
        }

        private PictureBox CreateProductPictureBox(ProductItem product, Size size, Point location)
        {
            PictureBox pic = new PictureBox
            {
                Size = size,
                Location = location,
                BackColor = Color.White,
                SizeMode = PictureBoxSizeMode.Zoom,
                Cursor = Cursors.Hand
            };

            Image img = AppHelper.GetProductImage(product);
            if (img != null)
            {
                pic.Image = img;
                pic.Click += (s, e) => ShowPhotoLightbox(product);
            }
            else
            {
                pic.BackColor = ColSurfaceAlt;
                pic.Paint += (s, e) =>
                {
                    using (Font f = new Font("Segoe UI", 8f, FontStyle.Bold))
                    using (SolidBrush b = new SolidBrush(ColTextMuted))
                    {
                        StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                        e.Graphics.DrawString(T("Fotoğraf\nEkle", "Add\nPhoto"), f, b, new RectangleF(0, 0, pic.Width, pic.Height), sf);
                    }
                };
                pic.Click += (s, e) => OpenProductEditDialog(product);
            }

            return pic;
        }

        // =====================================================================
        // CATALOG & SUMMARY CARDS
        // =====================================================================
        private Control CreateCatalogSummaryCardList(ProductItem prod, int width, bool isCatalogMode)
        {
            int totalCount = store.CurrentRooms.Sum(r => r.GetQuantity(prod.Id));
            var roomsBreakdown = store.CurrentRooms
                .Where(r => r.GetQuantity(prod.Id) > 0)
                .Select(r => $"{r.Name}: {r.GetQuantity(prod.Id)}")
                .ToList();

            bool isLaptop = IsLaptopMode;
            var serialsInRooms = isLaptop
                ? store.CurrentRooms
                    .Where(r => r.GetSerials(prod.Id).Count > 0)
                    .Select(r => $"{r.Name} ({string.Join(", ", r.GetSerials(prod.Id).Select(sr => sr.SerialNo + ":" + L(sr.Status)))})")
                    .ToList()
                : new List<string>();

            Panel card = new Panel
            {
                Tag = "list-card",
                Size = new Size(width, serialsInRooms.Count > 0 ? 96 : 82),
                BackColor = ColCard,
                Margin = new Padding(2, 4, 2, 4)
            };
            card.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
            };

            PictureBox pic = CreateProductPictureBox(prod, new Size(62, 62), new Point(10, 10));
            card.Controls.Add(pic);

            string breakdownText = roomsBreakdown.Count > 0
                ? T("Oda Dağılımı: ", "Rooms: ") + string.Join("  |  ", roomsBreakdown)
                : T("Henüz hiçbir odada sayılmadı (0)", "Not counted in any room (0)");

            Label lblName = new Label
            {
                Text = L(prod.Name),
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(84, 12),
                Size = new Size(Math.Max(160, width - 410), 24),
                AutoEllipsis = true
            };

            Label lblBreakdown = new Label
            {
                Text = breakdownText,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Regular),
                ForeColor = ColTextMuted,
                Location = new Point(84, 38),
                Size = new Size(Math.Max(160, width - 410), 20),
                AutoEllipsis = true
            };

            if (serialsInRooms.Count > 0)
            {
                Label lblNotes = new Label
                {
                    Text = string.Join("  |  ", serialsInRooms),
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    ForeColor = ColSecondary,
                    Location = new Point(84, 62),
                    Size = new Size(Math.Max(160, width - 410), 20),
                    AutoEllipsis = true
                };
                card.Controls.Add(lblNotes);
            }

            Label lblTotalBadge = new Label
            {
                Text = IsEN ? $"Total: {totalCount}" : $"Toplam: {totalCount} Adet",
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = ColSecondary,
                Location = new Point(width - 315, 26),
                Size = new Size(165, 28),
                TextAlign = ContentAlignment.MiddleRight
            };

            card.Controls.Add(lblName);
            card.Controls.Add(lblBreakdown);
            card.Controls.Add(lblTotalBadge);

            if (isCatalogMode)
            {
                Button btnEdit = new Button
                {
                    Text = T("Düzenle", "Edit"),
                    Location = new Point(width - 140, 24),
                    Size = new Size(80, 32),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColSurfaceAlt,
                    ForeColor = ColTextDark,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnEdit.FlatAppearance.BorderSize = 0;
                btnEdit.Click += (s, e) => OpenProductEditDialog(prod);

                Button btnDel = new Button
                {
                    Text = T("Sil", "Del"),
                    Location = new Point(width - 54, 24),
                    Size = new Size(44, 32),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColDangerBg,
                    ForeColor = ColDanger,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnDel.FlatAppearance.BorderSize = 0;
                btnDel.Click += (s, e) => DeleteProductCompletely(prod);

                card.Resize += (s, e) =>
                {
                    lblName.Width = Math.Max(160, card.Width - 410);
                    lblBreakdown.Width = Math.Max(160, card.Width - 410);
                    lblTotalBadge.Location = new Point(card.Width - 315, 26);
                    btnEdit.Location = new Point(card.Width - 140, 24);
                    btnDel.Location = new Point(card.Width - 54, 24);
                };

                card.Controls.Add(btnEdit);
                card.Controls.Add(btnDel);
            }
            else
            {
                lblTotalBadge.Location = new Point(width - 185, 26);
                card.Resize += (s, e) =>
                {
                    lblName.Width = Math.Max(160, card.Width - 290);
                    lblBreakdown.Width = Math.Max(160, card.Width - 290);
                    lblTotalBadge.Location = new Point(card.Width - 185, 26);
                };
            }

            return card;
        }

        private Control CreateCatalogSummaryCardGrid(ProductItem prod, bool isCatalogMode)
        {
            Panel card = new Panel
            {
                Size = new Size(218, 268),
                BackColor = ColCard,
                Margin = new Padding(6)
            };
            card.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 1))
                    e.Graphics.DrawRectangle(p, 0, 0, card.Width - 1, card.Height - 1);
            };

            PictureBox pic = CreateProductPictureBox(prod, new Size(198, 145), new Point(10, 10));
            card.Controls.Add(pic);

            int totalCount = store.CurrentRooms.Sum(r => r.GetQuantity(prod.Id));
            int totalSerials = IsLaptopMode ? store.CurrentRooms.Sum(r => r.GetSerials(prod.Id).Count) : 0;

            Label lblName = new Label
            {
                Text = L(prod.Name),
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(10, 162),
                Size = new Size(198, 38),
                AutoEllipsis = true
            };

            Label lblTotal = new Label
            {
                Text = IsLaptopMode
                    ? (IsEN ? $"Total: {totalCount}  •  {totalSerials} SN" : $"Toplam: {totalCount} Adet  •  {totalSerials} Seri")
                    : (IsEN ? $"Grand Total: {totalCount}" : $"Genel Toplam: {totalCount} Adet"),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = ColSecondary,
                Location = new Point(10, 202),
                AutoSize = true
            };

            card.Controls.Add(lblName);
            card.Controls.Add(lblTotal);

            if (isCatalogMode)
            {
                Button btnEdit = new Button
                {
                    Text = T("Düzenle", "Edit"),
                    Location = new Point(10, 228),
                    Size = new Size(138, 28),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColSurfaceAlt,
                    ForeColor = ColTextDark,
                    Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnEdit.FlatAppearance.BorderSize = 0;
                btnEdit.Click += (s, e) => OpenProductEditDialog(prod);

                Button btnDel = new Button
                {
                    Text = T("Sil", "Del"),
                    Location = new Point(154, 228),
                    Size = new Size(54, 28),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = ColDangerBg,
                    ForeColor = ColDanger,
                    Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnDel.FlatAppearance.BorderSize = 0;
                btnDel.Click += (s, e) => DeleteProductCompletely(prod);

                card.Controls.Add(btnEdit);
                card.Controls.Add(btnDel);
            }
            else
            {
                var roomsBreakdown = store.CurrentRooms
                    .Where(r => r.GetQuantity(prod.Id) > 0)
                    .Select(r => $"{r.Name}: {r.GetQuantity(prod.Id)}")
                    .ToList();

                Label lblBreak = new Label
                {
                    Text = roomsBreakdown.Count > 0 ? string.Join(", ", roomsBreakdown) : T("Odalarda yok", "Not in rooms"),
                    Font = new Font("Segoe UI", 8f),
                    ForeColor = ColTextMuted,
                    Location = new Point(10, 226),
                    Size = new Size(198, 32),
                    AutoEllipsis = true
                };
                card.Controls.Add(lblBreak);
            }

            return card;
        }

        private Panel CreateEmptyStatePanel(string title, string desc)
        {
            Panel p = new Panel
            {
                Tag = "list-card",
                Size = new Size(Math.Max(520, mainCardsPanel.ClientSize.Width - 28), 160),
                BackColor = ColCard,
                Margin = new Padding(4)
            };
            p.Paint += (s, e) =>
            {
                using (Pen pen = new Pen(ColBorder, 1))
                {
                    pen.DashStyle = DashStyle.Dash;
                    e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1);
                }
            };

            Label lblT = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(20, 40),
                AutoSize = true
            };

            Label lblD = new Label
            {
                Text = desc,
                Font = new Font("Segoe UI", 9.5f),
                ForeColor = ColTextMuted,
                Location = new Point(20, 72),
                Size = new Size(p.Width - 40, 60)
            };

            p.Controls.Add(lblT);
            p.Controls.Add(lblD);
            return p;
        }

        private void OpenLaptopSerialTableDialog(RoomData room, ProductItem product)
        {
            using (var dlg = new LaptopSerialTableDialog(store, room, product))
            {
                dlg.ShowDialog(this);
                AppHelper.SaveStore(store);
                RefreshAll();
            }
        }

        private void OnPrimaryActionClicked()
        {
            if (activeTab == "rooms")
            {
                var room = store.CurrentRooms.FirstOrDefault(r => r.Id == currentRoomId);
                if (room == null) return;

                using (var dlg = new AddProductToRoomDialog(store, room))
                {
                    dlg.ShowDialog(this);
                    AppHelper.SaveStore(store);
                    RefreshAll();
                }
            }
            else if (activeTab == "catalog")
            {
                OpenProductEditDialog(null);
            }
        }

        private void OpenRoomDialog(RoomData existingRoom)
        {
            using (Form dlg = new Form())
            {
                dlg.Text = existingRoom == null ? T("Yeni Oda Ekle", "Add New Room") : T("Oda Bilgilerini Düzenle", "Edit Room");
                dlg.Size = new Size(420, 265);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = ColCard;
                dlg.ForeColor = ColTextDark;
                dlg.Font = new Font("Segoe UI", 9.5f);
                dlg.HandleCreated += (s, e) => AppHelper.ApplyWindowTitleBarTheme(dlg, store.DarkMode);

                Label lbl1 = new Label { Text = T("Oda / Bölüm Adı *", "Room / Location Name *"), Location = new Point(20, 20), AutoSize = true, ForeColor = ColTextDark, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
                TextBox txtName = new TextBox { Location = new Point(20, 44), Width = 360, BackColor = ColInputBg, ForeColor = ColTextDark, BorderStyle = BorderStyle.FixedSingle, Text = existingRoom != null ? existingRoom.Name : "" };

                Label lbl2 = new Label { Text = T("Açıklama (İsteğe Bağlı)", "Note / Description (Optional)"), Location = new Point(20, 86), AutoSize = true, ForeColor = ColTextDark, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
                TextBox txtNote = new TextBox { Location = new Point(20, 110), Width = 360, BackColor = ColInputBg, ForeColor = ColTextDark, BorderStyle = BorderStyle.FixedSingle, Text = existingRoom != null ? L(existingRoom.Note) : "" };

                Button btnSave = new Button
                {
                    Text = T("Kaydet", "Save"),
                    Location = new Point(265, 165),
                    Size = new Size(115, 38),
                    BackColor = ColPrimary,
                    ForeColor = ColPrimaryFore,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnSave.FlatAppearance.BorderSize = 0;

                btnSave.Click += (s, e) =>
                {
                    string name = txtName.Text.Trim();
                    if (string.IsNullOrEmpty(name)) return;

                    if (existingRoom != null)
                    {
                        existingRoom.Name = name;
                        existingRoom.Note = txtNote.Text.Trim();
                    }
                    else
                    {
                        var newRoom = new RoomData
                        {
                            Id = (IsLaptopMode ? "lr_" : "r_") + DateTime.Now.Ticks,
                            Name = name,
                            Note = txtNote.Text.Trim()
                        };
                        store.CurrentRooms.Add(newRoom);
                        currentRoomId = newRoom.Id;
                    }

                    AppHelper.SaveStore(store);
                    RefreshAll();
                    dlg.DialogResult = DialogResult.OK;
                };

                dlg.Controls.AddRange(new Control[] { lbl1, txtName, lbl2, txtNote, btnSave });
                dlg.AcceptButton = btnSave;
                dlg.ShowDialog(this);
            }
        }

        private void DeleteCurrentRoom()
        {
            var room = store.CurrentRooms.FirstOrDefault(r => r.Id == currentRoomId);
            if (room == null) return;

            var res = MessageBox.Show(
                T($"\"{room.Name}\" odasını silmek istediğinize emin misiniz?", $"Are you sure you want to delete room \"{room.Name}\"?"),
                T("Odayı Sil", "Delete Room"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (res == DialogResult.Yes)
            {
                store.CurrentRooms.Remove(room);
                currentRoomId = store.CurrentRooms.FirstOrDefault()?.Id;
                AppHelper.SaveStore(store);
                RefreshAll();
            }
        }

        private void RemoveProductFromCurrentRoom(RoomData room, ProductItem product)
        {
            var res = MessageBox.Show(
                T($"\"{L(product.Name)}\" ürününü bu odadan kaldırmak istiyor musunuz?", $"Remove \"{L(product.Name)}\" from this room?"),
                T("Odadan Kaldır", "Remove Item"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (res == DialogResult.Yes)
            {
                room.RemoveProduct(product.Id);
                AppHelper.SaveStore(store);
                RefreshAll();
            }
        }

        private void DeleteProductCompletely(ProductItem product)
        {
            var res = MessageBox.Show(
                T($"\"{L(product.Name)}\" ürününü tüm odalardan silmek istediğinize emin misiniz?", $"Delete \"{L(product.Name)}\" from catalog and all rooms?"),
                T("Ürünü Sil", "Delete Product"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);

            if (res == DialogResult.Yes)
            {
                store.CurrentProducts.RemoveAll(p => p.Id == product.Id);
                foreach (var r in store.CurrentRooms)
                    r.RemoveProduct(product.Id);

                AppHelper.ClearImageCache(product.Id);
                AppHelper.SaveStore(store);
                RefreshAll();
            }
        }

        private void OpenProductEditDialog(ProductItem existingProduct)
        {
            using (Form dlg = new Form())
            {
                dlg.Text = existingProduct == null
                    ? (IsLaptopMode ? T("Laptop Havuzuna Yeni Model Ekle", "Add New Laptop Model") : T("Havuza Yeni Ürün Tanımla", "Add New Product"))
                    : (IsLaptopMode ? T("Laptop Modeli ve Fotoğrafını Düzenle", "Edit Laptop Model & Photo") : T("Ürün Adı ve Fotoğrafını Düzenle", "Edit Product Name & Photo"));
                dlg.Size = new Size(460, 360);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = ColCard;
                dlg.ForeColor = ColTextDark;
                dlg.Font = new Font("Segoe UI", 9.5f);
                dlg.HandleCreated += (s, e) => AppHelper.ApplyWindowTitleBarTheme(dlg, store.DarkMode);

                string tempPhotoBase64 = existingProduct != null ? existingProduct.PhotoBase64 : null;

                Label lblName = new Label { Text = T("Ürün Adı *", "Product Name *"), Location = new Point(20, 18), AutoSize = true, ForeColor = ColTextDark, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
                TextBox txtName = new TextBox { Location = new Point(20, 42), Width = 400, BackColor = ColInputBg, ForeColor = ColTextDark, BorderStyle = BorderStyle.FixedSingle, Text = existingProduct != null ? L(existingProduct.Name) : "" };

                Label lblPhoto = new Label { Text = T("Ürün Fotoğrafı", "Product Photo"), Location = new Point(20, 84), AutoSize = true, ForeColor = ColTextDark, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };

                PictureBox picPreview = new PictureBox
                {
                    Location = new Point(20, 110),
                    Size = new Size(125, 125),
                    BackColor = Color.White,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BorderStyle = BorderStyle.FixedSingle
                };

                if (existingProduct != null)
                {
                    Image existingImg = AppHelper.GetProductImage(existingProduct);
                    if (existingImg != null) picPreview.Image = existingImg;
                }

                Button btnPickPhoto = new Button
                {
                    Text = T("Bilgisayardan Fotoğraf Seç...", "Choose Photo from PC..."),
                    Location = new Point(160, 110),
                    Size = new Size(260, 38),
                    BackColor = ColPrimarySoft,
                    ForeColor = ColTextDark,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnPickPhoto.FlatAppearance.BorderSize = 0;

                Button btnClearPhoto = new Button
                {
                    Text = T("Fotoğrafı Kaldır", "Remove Photo"),
                    Location = new Point(160, 156),
                    Size = new Size(140, 32),
                    BackColor = ColSurfaceAlt,
                    ForeColor = ColTextMuted,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 8.5f)
                };
                btnClearPhoto.FlatAppearance.BorderSize = 0;

                btnPickPhoto.Click += (s, e) =>
                {
                    using (OpenFileDialog ofd = new OpenFileDialog())
                    {
                        ofd.Title = T("Fotoğraf Seç", "Choose Photo");
                        ofd.Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif";
                        if (ofd.ShowDialog(dlg) == DialogResult.OK)
                        {
                            try
                            {
                                tempPhotoBase64 = AppHelper.LoadAndResizeImageToBase64(ofd.FileName);
                                byte[] bytes = Convert.FromBase64String(tempPhotoBase64);
                                using (var ms = new MemoryStream(bytes))
                                {
                                    picPreview.Image = new Bitmap(Image.FromStream(ms));
                                }
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show(ex.Message);
                            }
                        }
                    }
                };

                btnClearPhoto.Click += (s, e) =>
                {
                    tempPhotoBase64 = null;
                    picPreview.Image = null;
                };

                Button btnSave = new Button
                {
                    Text = T("Kaydet", "Save"),
                    Location = new Point(300, 260),
                    Size = new Size(120, 40),
                    BackColor = ColPrimary,
                    ForeColor = ColPrimaryFore,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnSave.FlatAppearance.BorderSize = 0;

                btnSave.Click += (s, e) =>
                {
                    string name = txtName.Text.Trim();
                    if (string.IsNullOrEmpty(name)) return;

                    if (existingProduct != null)
                    {
                        existingProduct.Name = name;
                        existingProduct.PhotoBase64 = tempPhotoBase64;
                        AppHelper.ClearImageCache(existingProduct.Id);
                    }
                    else
                    {
                        bool addToLaptop = IsLaptopMode;
                        if (!IsLaptopMode && AppHelper.IsLaptopProduct(name))
                        {
                            var ask = MessageBox.Show(
                                T("Laptoplar ayrı 'Laptop Envanteri' bölümünde yönetilir.\n\n• EVET = Bu ürünü Laptop Envanteri'ne ekle ve oraya geç\n• HAYIR = Yine de Genel Envanter'e ekle\n• İPTAL = Vazgeç",
                                  "Laptops are managed in the separate 'Laptop Inventory' section.\n\n• YES = Add to Laptop Inventory and switch there\n• NO = Add to General Inventory anyway\n• CANCEL = Abort"),
                                T("Laptop Envanteri", "Laptop Inventory"),
                                MessageBoxButtons.YesNoCancel,
                                MessageBoxIcon.Question);
                            if (ask == DialogResult.Cancel) return;
                            addToLaptop = (ask == DialogResult.Yes);
                        }

                        var targetList = addToLaptop ? store.LaptopProducts : store.Products;
                        targetList.Insert(0, new ProductItem
                        {
                            Id = (addToLaptop ? "lp_" : "p_") + DateTime.Now.Ticks,
                            Name = name,
                            PhotoBase64 = tempPhotoBase64
                        });

                        if (addToLaptop && !IsLaptopMode)
                        {
                            AppHelper.SaveStore(store);
                            dlg.DialogResult = DialogResult.OK;
                            SwitchInventoryMode("laptop");
                            return;
                        }
                    }

                    AppHelper.SaveStore(store);
                    RefreshAll();
                    dlg.DialogResult = DialogResult.OK;
                };

                dlg.Controls.AddRange(new Control[] { lblName, txtName, lblPhoto, picPreview, btnPickPhoto, btnClearPhoto, btnSave });
                dlg.AcceptButton = btnSave;
                dlg.ShowDialog(this);
            }
        }

        private void ShowPhotoLightbox(ProductItem product)
        {
            Image img = AppHelper.GetProductImage(product);
            if (img == null) return;

            using (Form dlg = new Form())
            {
                dlg.Text = L(product.Name);
                dlg.Size = new Size(560, 560);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.BackColor = ColBg;
                dlg.HandleCreated += (s, e) => AppHelper.ApplyWindowTitleBarTheme(dlg, store.DarkMode);

                PictureBox pic = new PictureBox
                {
                    Dock = DockStyle.Fill,
                    Image = img,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BackColor = Color.White
                };
                dlg.Controls.Add(pic);
                dlg.ShowDialog(this);
            }
        }

        private void ExportToExcel()
        {
            if (IsLaptopMode)
            {
                ExportLaptopsToExcel();
                return;
            }

            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = T("Genel Envanter Excel Dosyasını Kaydet (.xlsx)", "Save General Inventory Excel (.xlsx)");
                sfd.Filter = "Excel Workbook (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv";
                sfd.FileName = $"Envanter_{DateTime.Now:yyyy-MM-dd}.xlsx";

                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        AppHelper.SyncActivePageRooms(store);
                        string ext = Path.GetExtension(sfd.FileName)?.ToLowerInvariant() ?? ".xlsx";
                        if (ext == ".csv")
                        {
                            // Matris formatında CSV dışa aktarma (Room;Ürün1;Ürün2;...)
                            StringBuilder sb = new StringBuilder();
                            var headerCells = new List<string> { "Room" };
                            headerCells.AddRange(store.Products.Select(p => $"\"{EscapeCsv(L(p.Name))}\""));
                            sb.AppendLine(string.Join(";", headerCells));

                            foreach (var room in store.Rooms)
                            {
                                var rowCells = new List<string> { $"\"{EscapeCsv(room.Name)}\"" };
                                foreach (var p in store.Products)
                                {
                                    int q = room.GetQuantity(p.Id);
                                    rowCells.Add(q > 0 ? q.ToString() : "");
                                }
                                sb.AppendLine(string.Join(";", rowCells));
                            }
                            try
                            {
                                File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                            }
                            catch (IOException)
                            {
                                throw new IOException(T("Bu dosya şu anda Excel'de açık! Lütfen önce dosyayı kapatın veya farklı bir isimle kaydedin.", "This file is currently open in Excel! Please close it first or save under a different name."));
                            }
                        }
                        else
                        {
                            ExcelHelper.ExportToXlsx(store, sfd.FileName);
                        }

                        MessageBox.Show(
                            T("Genel Envanter Excel dosyası başarıyla kaydedildi!\n\nBu dosyayı Excel'de düzenleyip 'Excel Yükle' ile geri içeri aktarabilirsiniz.",
                              "General Inventory Excel workbook saved successfully!\n\nYou can edit it in Excel and import it right back using 'Import Excel'."),
                            T("Excel Kaydedildi", "Excel Saved"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ex.Message, T("Hata", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void ImportFromExcel()
        {
            if (IsLaptopMode)
            {
                ImportLaptopsFromExcel();
                return;
            }

            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = T("Genel Envanter Excel Yükle (.xlsx / .xls / .csv)", "Import General Inventory Excel (.xlsx / .xls / .csv)");
                ofd.Filter = "Excel & CSV (*.xlsx;*.xlsm;*.xls;*.csv)|*.xlsx;*.xlsm;*.xls;*.csv|Excel Workbook (*.xlsx;*.xlsm;*.xls)|*.xlsx;*.xlsm;*.xls|CSV (*.csv)|*.csv";

                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    var modeChoice = MessageBox.Show(
                        T("Genel Envanter verileri nasıl yüklensin? (Laptop Envanteri etkilenmez)\n\n• EVET = Mevcut odaların üzerine ekle / güncelle (Birleştir)\n• HAYIR = Mevcut odaları temizle, sadece bu Excel'deki odaları yükle (Ürün fotoğrafları korunur)\n• İPTAL = Vazgeç",
                          "How would you like to import General Inventory Excel data? (Laptop Inventory is untouched)\n\n• YES = Merge / Update existing rooms\n• NO = Clear existing rooms and load only from this Excel (Product photos are preserved)\n• CANCEL = Abort"),
                        T("Excel İçe Aktarma", "Import from Excel"),
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);

                    if (modeChoice == DialogResult.Cancel) return;
                    bool replaceRooms = (modeChoice == DialogResult.No);

                    try
                    {
                        var res = ExcelHelper.ImportFromExcelOrCsv(store, ofd.FileName, replaceRooms);
                        if (store.CurrentRooms.Count > 0 && (currentRoomId == null || !store.CurrentRooms.Any(r => r.Id == currentRoomId)))
                        {
                            currentRoomId = store.CurrentRooms[0].Id;
                        }
                        AppHelper.SaveStore(store);
                        RefreshAll();

                        MessageBox.Show(
                            T($"Genel Envanter Excel verileri başarıyla yüklendi!\n\n• İşlenen Oda Sayısı: {res.RoomsImported}\n• Yeni Eklenen Ürün Çeşidi: {res.ProductsAdded}\n• Güncellenen Ürün Hücresi: {res.CellEntriesUpdated}",
                              $"General Inventory Excel data imported successfully!\n\n• Rooms Processed: {res.RoomsImported}\n• New Product Types Added: {res.ProductsAdded}\n• Product Cells Updated: {res.CellEntriesUpdated}"),
                            T("İçe Aktarma Tamamlandı", "Import Completed"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(
                            T("Excel dosyası okunurken hata oluştu:\n", "Error reading Excel file:\n") + ex.Message,
                            T("Hata", "Error"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void ExportLaptopsToExcel()
        {
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                sfd.Title = T("Laptop Envanteri Excel Dosyasını Kaydet (.xlsx)", "Save Laptop Inventory Excel (.xlsx)");
                sfd.Filter = "Excel Workbook (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv";
                sfd.FileName = $"Laptop_Envanteri_{DateTime.Now:yyyy-MM-dd}.xlsx";

                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        string ext = Path.GetExtension(sfd.FileName)?.ToLowerInvariant() ?? ".xlsx";
                        if (ext == ".csv")
                            ExcelHelper.ExportLaptopsToCsv(store, sfd.FileName);
                        else
                            ExcelHelper.ExportLaptopsToXlsx(store, sfd.FileName);

                        MessageBox.Show(
                            T("Laptop Envanteri başarıyla Excel olarak kaydedildi!\n\n• 1. Sekme (Laptop_Seri_Nolar): Room | Laptop | NO | SERİ NO | DURUM\n• 2. Sekme (Laptop_Matris): Oda x Laptop adet özeti\n\nExcel'de düzenleyip 'Laptop Excel Yükle' ile geri aktarabilirsiniz.",
                              "Laptop Inventory saved to Excel successfully!\n\n• Sheet 1 (Laptop_Serials): Room | Laptop | NO | SERIAL NO | STATUS\n• Sheet 2 (Laptop_Matrix): Room x Laptop count matrix\n\nEdit in Excel and import back via 'Import Laptop Excel'."),
                            T("Laptop Excel Kaydedildi", "Laptop Excel Saved"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ex.Message, T("Hata", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void ImportLaptopsFromExcel()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = T("Laptop Envanteri Excel Yükle (.xlsx / .xls / .csv)", "Import Laptop Inventory Excel (.xlsx / .xls / .csv)");
                ofd.Filter = "Excel & CSV (*.xlsx;*.xlsm;*.xls;*.csv)|*.xlsx;*.xlsm;*.xls;*.csv|Excel Workbook (*.xlsx;*.xlsm;*.xls)|*.xlsx;*.xlsm;*.xls|CSV (*.csv)|*.csv";

                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    var modeChoice = MessageBox.Show(
                        T("Laptop Envanteri Excel listesi nasıl yüklensin? (Genel Envanter etkilenmez)\n\n• EVET = Mevcut laptop odaları ve seri nolarıyla birleştir / güncelle\n• HAYIR = Laptop Envanteri odalarını temizle, sadece bu Excel'dekileri yükle\n• İPTAL = Vazgeç",
                          "How would you like to import the Laptop Inventory Excel list? (General Inventory is untouched)\n\n• YES = Merge / Update existing laptop rooms & serial numbers\n• NO = Clear Laptop Inventory rooms and load only from this Excel\n• CANCEL = Abort"),
                        T("Laptop Excel Yükle", "Import Laptop Excel"),
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);

                    if (modeChoice == DialogResult.Cancel) return;
                    bool replaceExisting = (modeChoice == DialogResult.No);

                    try
                    {
                        var res = ExcelHelper.ImportLaptopsFromExcelOrCsv(store, ofd.FileName, replaceExisting);
                        if (store.CurrentRooms.Count > 0 && (currentRoomId == null || !store.CurrentRooms.Any(r => r.Id == currentRoomId)))
                        {
                            currentRoomId = store.CurrentRooms[0].Id;
                        }
                        AppHelper.SaveStore(store);
                        RefreshAll();

                        MessageBox.Show(
                            T($"Laptop Envanteri Excel listesi başarıyla yüklendi!\n\n• İşlenen Oda Sayısı: {res.RoomsImported}\n• Yeni Eklenen Laptop Seri No: {res.SerialsImported}\n• Güncellenen Seri No: {res.SerialsUpdated}\n• Güncellenen Adet Hücresi: {res.CellEntriesUpdated}\n• Yeni Laptop Modeli: {res.ProductsAdded}",
                              $"Laptop Inventory Excel list imported successfully!\n\n• Rooms Processed: {res.RoomsImported}\n• New Serial Numbers Added: {res.SerialsImported}\n• Existing Serials Updated: {res.SerialsUpdated}\n• Count Cells Updated: {res.CellEntriesUpdated}\n• New Laptop Models Added: {res.ProductsAdded}"),
                            T("Laptop Excel Yüklendi", "Laptop Excel Imported"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(
                            T("Laptop Excel dosyası okunurken hata oluştu:\n", "Error reading Laptop Excel file:\n") + ex.Message,
                            T("Hata", "Error"),
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                }
            }
        }

        private string EscapeCsv(string val) => (val ?? "").Replace("\"", "\"\"");

        private void ResetAllData()
        {
            string msg = IsLaptopMode
                ? T("SADECE LAPTOP ENVANTERİ'NDEKİ TÜM ODALARI, MODELLERİ VE SERİ NOLARI SİLMEK İSTEDİĞİNİZE EMİN MİSİNİZ?\n(Genel Envanter korunur)",
                    "ARE YOU SURE YOU WANT TO DELETE ALL ROOMS, MODELS AND SERIALS IN LAPTOP INVENTORY?\n(General Inventory is preserved)")
                : T("SADECE GENEL ENVANTER'DEKİ TÜM ODALARI VE ÜRÜNLERİ SİLMEK İSTEDİĞİNİZE EMİN MİSİNİZ?\n(Laptop Envanteri korunur)",
                    "ARE YOU SURE YOU WANT TO DELETE ALL ROOMS AND PRODUCTS IN GENERAL INVENTORY?\n(Laptop Inventory is preserved)");

            var res = MessageBox.Show(
                msg,
                T("Sıfırla", "Reset Inventory"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            if (res == DialogResult.Yes)
            {
                AppHelper.ClearImageCache();
                store.CurrentRooms.Clear();
                store.CurrentPages.Clear();
                store.CurrentProducts.Clear();
                store.CurrentActivePageId = "";
                AppHelper.EnsureCurrentMonthPage(store, null, true);
                currentRoomId = null;
                AppHelper.SaveStore(store);
                RefreshAll();
            }
        }
    }

    // =========================================================================
    // LAPTOP SERIAL TABLE DIALOG (NO | SERIAL NO | STATUS)
    // =========================================================================
    public class LaptopSerialTableDialog : Form
    {
        private readonly InventoryStore store;
        private readonly RoomData room;
        private readonly ProductItem product;
        private List<SerialRecord> serials;

        private string editingSerialId = null;
        private TextBox txtSerialNo;
        private TextBox txtStatus;
        private Button btnAddOrUpdate;
        private Button btnCancelEdit;
        private SmoothFlowPanel tableRowsPanel;
        private Label lblSubInfo;
        private Button btnSyncQty;

        private bool IsEN => store.Language == "en";
        private string T(string tr, string en) => IsEN ? en : tr;
        private string L(string raw) => AppHelper.LocalizeText(raw, IsEN);

        private Color ColPrimary => AppHelper.GetPrimaryColor(store.ColorTheme, store.DarkMode);
        private Color ColPrimaryFore => AppHelper.GetPrimaryForeColor(store.ColorTheme, store.DarkMode);
        private Color ColSecondary => AppHelper.GetSecondaryColor(store.ColorTheme, store.DarkMode);
        private Color ColSecondaryFore => AppHelper.GetSecondaryForeColor(store.ColorTheme, store.DarkMode);
        private Color ColBg => AppHelper.GetBgColor(store.ColorTheme, store.DarkMode);
        private Color ColCard => AppHelper.GetCardColor(store.ColorTheme, store.DarkMode);
        private Color ColSurfaceAlt => AppHelper.GetSurfaceAltColor(store.ColorTheme, store.DarkMode);
        private Color ColTextDark => store.DarkMode ? Color.FromArgb(248, 250, 252) : Color.FromArgb(15, 23, 42);
        private Color ColBorder => AppHelper.GetBorderColor(store.ColorTheme, store.DarkMode);
        private Color ColDanger => store.DarkMode ? Color.FromArgb(251, 113, 133) : Color.FromArgb(220, 38, 38);
        private Color ColDangerBg => store.DarkMode ? Color.FromArgb(64, 14, 22) : Color.FromArgb(254, 226, 226);

        public LaptopSerialTableDialog(InventoryStore store, RoomData room, ProductItem product)
        {
            this.store = store;
            this.room = room;
            this.product = product;
            this.serials = room.GetSerials(product.Id);

            this.Text = T($"Laptop Seri No Tablosu — {product.Name}", $"Laptop Serial Number Table — {L(product.Name)}");
            this.Size = new Size(720, 650);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = ColCard;
            this.ForeColor = ColTextDark;
            this.Font = new Font("Segoe UI", 9.5f);

            BuildTableUI();
            RenderTableRows();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            AppHelper.ApplyWindowTitleBarTheme(this, store.DarkMode);
        }

        private void BuildTableUI()
        {
            Panel topInfo = new Panel
            {
                Location = new Point(18, 14),
                Size = new Size(668, 66),
                BackColor = ColBg
            };

            PictureBox pic = new PictureBox
            {
                Location = new Point(8, 5),
                Size = new Size(56, 56),
                BackColor = Color.White,
                SizeMode = PictureBoxSizeMode.Zoom
            };
            Image img = AppHelper.GetProductImage(product);
            if (img != null) pic.Image = img;

            Label lblTitle = new Label
            {
                Text = $"{L(product.Name).ToUpperInvariant()} — " + T("SERİ NO & DURUM", "SERIAL NO & STATUS"),
                Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(74, 10),
                Size = new Size(376, 24),
                AutoEllipsis = true
            };

            lblSubInfo = new Label
            {
                Text = "",
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                ForeColor = ColSecondary,
                Location = new Point(74, 36),
                Size = new Size(376, 20),
                AutoEllipsis = true
            };

            Button btnImportSingleLaptop = new Button
            {
                Text = T("Excel Yükle", "Import Excel"),
                Location = new Point(458, 17),
                Size = new Size(98, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColSurfaceAlt,
                ForeColor = ColTextDark,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnImportSingleLaptop.FlatAppearance.BorderColor = ColBorder;
            btnImportSingleLaptop.FlatAppearance.BorderSize = 1;
            btnImportSingleLaptop.Click += (s, e) => ImportSingleLaptopExcel();

            Button btnExportSingleLaptop = new Button
            {
                Text = T("Excel İndir", "Export Excel"),
                Location = new Point(562, 17),
                Size = new Size(98, 32),
                FlatStyle = FlatStyle.Flat,
                BackColor = ColSecondary,
                ForeColor = ColSecondaryFore,
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnExportSingleLaptop.FlatAppearance.BorderSize = 0;
            btnExportSingleLaptop.Click += (s, e) => ExportSingleLaptopExcel();

            topInfo.Controls.AddRange(new Control[] { pic, lblTitle, lblSubInfo, btnImportSingleLaptop, btnExportSingleLaptop });

            Label lblSerialInput = new Label
            {
                Text = T("SERİ NO:", "SERIAL NO:"),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(18, 90),
                AutoSize = true
            };

            txtSerialNo = new TextBox
            {
                Location = new Point(18, 112),
                Size = new Size(235, 30),
                BackColor = ColBg,
                ForeColor = ColTextDark,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold)
            };

            Label lblStatusInput = new Label
            {
                Text = T("DURUM (Örn: Aktif, Depoda, Arızalı):", "STATUS (e.g. Active, In Stock, Broken):"),
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(265, 90),
                AutoSize = true
            };

            txtStatus = new TextBox
            {
                Location = new Point(265, 112),
                Size = new Size(225, 30),
                BackColor = ColBg,
                ForeColor = ColTextDark,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10f)
            };

            KeyEventHandler enterHandler = (s, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.SuppressKeyPress = true;
                    SaveSerialRow();
                }
            };
            txtSerialNo.KeyDown += enterHandler;
            txtStatus.KeyDown += enterHandler;

            btnAddOrUpdate = new Button
            {
                Text = T("+ Tabloya Ekle", "+ Add Row"),
                Location = new Point(500, 110),
                Size = new Size(125, 32),
                BackColor = ColPrimary,
                ForeColor = ColPrimaryFore,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnAddOrUpdate.FlatAppearance.BorderSize = 0;
            btnAddOrUpdate.Click += (s, e) => SaveSerialRow();

            btnCancelEdit = new Button
            {
                Text = T("İptal", "Cancel"),
                Location = new Point(630, 110),
                Size = new Size(56, 32),
                BackColor = ColSurfaceAlt,
                ForeColor = ColTextDark,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Visible = false,
                Cursor = Cursors.Hand
            };
            btnCancelEdit.FlatAppearance.BorderSize = 0;
            btnCancelEdit.Click += (s, e) => CancelEditMode();

            Panel tableHeader = new Panel
            {
                Location = new Point(18, 154),
                Size = new Size(668, 38),
                BackColor = ColSurfaceAlt
            };
            tableHeader.Paint += (s, e) =>
            {
                using (Pen p = new Pen(ColBorder, 2))
                {
                    e.Graphics.DrawRectangle(p, 1, 1, tableHeader.Width - 2, tableHeader.Height - 2);
                    e.Graphics.DrawLine(p, 65, 0, 65, tableHeader.Height);
                    e.Graphics.DrawLine(p, 325, 0, 325, tableHeader.Height);
                    e.Graphics.DrawLine(p, 535, 0, 535, tableHeader.Height);
                }
            };

            Label colNo = new Label { Text = "NO", Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = ColTextDark, Location = new Point(16, 9), AutoSize = true };
            Label colSerial = new Label { Text = T("SERİ NO", "SERIAL NO"), Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = ColTextDark, Location = new Point(78, 9), AutoSize = true };
            Label colStatus = new Label { Text = T("DURUM", "STATUS"), Font = new Font("Segoe UI", 10f, FontStyle.Bold), ForeColor = ColTextDark, Location = new Point(338, 9), AutoSize = true };
            Label colAct = new Label { Text = T("DÜZELT / SİL", "EDIT / DEL"), Font = new Font("Segoe UI", 9f, FontStyle.Bold), ForeColor = ColTextDark, Location = new Point(545, 10), AutoSize = true };

            tableHeader.Controls.AddRange(new Control[] { colNo, colSerial, colStatus, colAct });

            tableRowsPanel = new SmoothFlowPanel
            {
                Location = new Point(18, 192),
                Size = new Size(668, 345),
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = ColBg,
                BorderStyle = BorderStyle.FixedSingle
            };

            btnSyncQty = new Button
            {
                Text = "",
                Location = new Point(18, 550),
                Size = new Size(340, 40),
                BackColor = ColSecondary,
                ForeColor = ColSecondaryFore,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnSyncQty.FlatAppearance.BorderSize = 0;
            btnSyncQty.Click += (s, e) =>
            {
                room.SetQuantity(product.Id, serials.Count);
                AppHelper.SaveStore(store);
                UpdateCounters();
                MessageBox.Show(
                    T($"\"{L(product.Name)}\" adedi tablodaki seri no sayısına ({serials.Count}) eşitlendi.",
                      $"\"{L(product.Name)}\" quantity synced to {serials.Count}."),
                    T("Tamam", "Done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            };

            Button btnClose = new Button
            {
                Text = T("Kaydet ve Kapat", "Save & Close"),
                Location = new Point(526, 550),
                Size = new Size(160, 40),
                BackColor = ColPrimary,
                ForeColor = ColPrimaryFore,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnClose.FlatAppearance.BorderSize = 0;
            btnClose.Click += (s, e) =>
            {
                AppHelper.SaveStore(store);
                this.DialogResult = DialogResult.OK;
                this.Close();
            };

            this.Controls.AddRange(new Control[]
            {
                topInfo, lblSerialInput, txtSerialNo, lblStatusInput, txtStatus,
                btnAddOrUpdate, btnCancelEdit, tableHeader, tableRowsPanel,
                btnSyncQty, btnClose
            });
        }

        private void SaveSerialRow()
        {
            string sNo = (txtSerialNo.Text ?? "").Trim();
            string st = (txtStatus.Text ?? "").Trim();
            if (string.IsNullOrEmpty(sNo))
            {
                MessageBox.Show(T("Lütfen Seri No girin.", "Please enter a Serial Number."), T("Uyarı", "Warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtSerialNo.Focus();
                return;
            }
            if (string.IsNullOrEmpty(st))
                st = T("Aktif", "Active");

            if (editingSerialId != null)
            {
                var existing = serials.FirstOrDefault(x => x.Id == editingSerialId);
                if (existing != null)
                {
                    existing.SerialNo = sNo;
                    existing.Status = st;
                }
                CancelEditMode();
            }
            else
            {
                serials.Add(new SerialRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    SerialNo = sNo,
                    Status = st
                });
                txtSerialNo.Text = "";
                txtStatus.Text = "";
                txtSerialNo.Focus();
            }

            AppHelper.SaveStore(store);
            RenderTableRows();
        }

        private void StartEditRow(SerialRecord rec)
        {
            editingSerialId = rec.Id;
            txtSerialNo.Text = rec.SerialNo;
            txtStatus.Text = L(rec.Status);
            btnAddOrUpdate.Text = T("Güncelle", "Update");
            btnAddOrUpdate.BackColor = ColSecondary;
            btnAddOrUpdate.ForeColor = ColSecondaryFore;
            btnCancelEdit.Visible = true;
            txtSerialNo.Focus();
            RenderTableRows();
        }

        private void CancelEditMode()
        {
            editingSerialId = null;
            txtSerialNo.Text = "";
            txtStatus.Text = "";
            btnAddOrUpdate.Text = T("+ Tabloya Ekle", "+ Add Row");
            btnAddOrUpdate.BackColor = ColPrimary;
            btnAddOrUpdate.ForeColor = ColPrimaryFore;
            btnCancelEdit.Visible = false;
            RenderTableRows();
        }

        private void DeleteRow(SerialRecord rec)
        {
            serials.RemoveAll(x => x.Id == rec.Id);
            if (editingSerialId == rec.Id)
                CancelEditMode();
            AppHelper.SaveStore(store);
            RenderTableRows();
        }

        private void ExportSingleLaptopExcel()
        {
            using (SaveFileDialog sfd = new SaveFileDialog())
            {
                string safeName = string.Concat(product.Name.Where(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == ' ')).Trim().Replace(' ', '_');
                if (string.IsNullOrEmpty(safeName)) safeName = "Laptop";
                sfd.Title = T("Bu Laptopun Excel Listesini Kaydet", "Save This Laptop's Excel List");
                sfd.Filter = "Excel Workbook (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv";
                sfd.FileName = $"{safeName}_SeriNolar_{DateTime.Now:yyyy-MM-dd}.xlsx";

                if (sfd.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        string ext = Path.GetExtension(sfd.FileName)?.ToLowerInvariant() ?? ".xlsx";
                        if (ext == ".csv")
                            ExcelHelper.ExportLaptopsToCsv(store, sfd.FileName, room, product);
                        else
                            ExcelHelper.ExportLaptopsToXlsx(store, sfd.FileName, room, product);

                        MessageBox.Show(
                            T($"\"{L(product.Name)}\" seri no listesi Excel olarak kaydedildi.", $"\"{L(product.Name)}\" serial list exported to Excel."),
                            T("Tamam", "Done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ex.Message, T("Hata", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void ImportSingleLaptopExcel()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Title = T("Bu Laptop İçin Excel'den Seri No Yükle", "Import Serial Numbers for This Laptop");
                ofd.Filter = "Excel & CSV (*.xlsx;*.xlsm;*.xls;*.csv)|*.xlsx;*.xlsm;*.xls;*.csv|Excel Workbook (*.xlsx;*.xlsm;*.xls)|*.xlsx;*.xlsm;*.xls|CSV (*.csv)|*.csv";

                if (ofd.ShowDialog(this) == DialogResult.OK)
                {
                    var choice = MessageBox.Show(
                        T("Seri numaraları nasıl yüklensin?\n\n• EVET = Mevcut listeye ekle / güncelle\n• HAYIR = Bu laptopun mevcut listesini temizle, sadece Excel'dekileri yükle\n• İPTAL = Vazgeç",
                          "How should serial numbers be imported?\n\n• YES = Merge / update existing list\n• NO = Clear this laptop's current list and load only from Excel\n• CANCEL = Abort"),
                        T("Laptop Excel Yükle", "Import Laptop Excel"),
                        MessageBoxButtons.YesNoCancel,
                        MessageBoxIcon.Question);

                    if (choice == DialogResult.Cancel) return;
                    bool replace = (choice == DialogResult.No);

                    try
                    {
                        var res = ExcelHelper.ImportLaptopsFromExcelOrCsv(store, ofd.FileName, replace, room, product);
                        this.serials = room.GetSerials(product.Id);
                        AppHelper.SaveStore(store);
                        RenderTableRows();

                        MessageBox.Show(
                            T($"Yükleme tamamlandı!\n\n• Yeni Eklenen Seri No: {res.SerialsImported}\n• Güncellenen: {res.SerialsUpdated}",
                              $"Import completed!\n\n• New Serials Added: {res.SerialsImported}\n• Updated: {res.SerialsUpdated}"),
                            T("Tamam", "Done"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(ex.Message, T("Hata", "Error"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void UpdateCounters()
        {
            lblSubInfo.Text = IsEN
                ? $"Room: {room.Name}   •   Room Quantity: {room.GetQuantity(product.Id)}   •   Recorded Serials: {serials.Count}"
                : $"Oda: {room.Name}   •   Oda Sayım Adedi: {room.GetQuantity(product.Id)}   •   Tablodaki Seri No: {serials.Count}";
            btnSyncQty.Text = IsEN
                ? $"Sync Item Quantity to Serial Count ({serials.Count})"
                : $"Ürün Adedini Seri No Sayısına Eşitle ({serials.Count})";
        }

        private void RenderTableRows()
        {
            UpdateCounters();
            tableRowsPanel.SuspendLayout();
            foreach (Control c in tableRowsPanel.Controls) c.Dispose();
            tableRowsPanel.Controls.Clear();

            for (int i = 0; i < serials.Count; i++)
            {
                var rec = serials[i];
                int rowNo = i + 1;
                bool isEditingThis = (rec.Id == editingSerialId);

                Panel row = new Panel
                {
                    Size = new Size(644, 42),
                    BackColor = isEditingThis ? AppHelper.GetSecondarySoftBg(store.ColorTheme, store.DarkMode) : ColCard,
                    Margin = new Padding(0)
                };
                row.Paint += (s, e) =>
                {
                    using (Pen p = new Pen(ColBorder, 1))
                    {
                        e.Graphics.DrawLine(p, 0, row.Height - 1, row.Width, row.Height - 1);
                        e.Graphics.DrawLine(p, 65, 0, 65, row.Height);
                        e.Graphics.DrawLine(p, 325, 0, 325, row.Height);
                        e.Graphics.DrawLine(p, 535, 0, 535, row.Height);
                    }
                };

                Label lblNo = new Label
                {
                    Text = rowNo.ToString(),
                    Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                    ForeColor = ColSecondary,
                    Location = new Point(6, 10),
                    Size = new Size(52, 22),
                    TextAlign = ContentAlignment.MiddleCenter
                };

                Label lblSerial = new Label
                {
                    Text = rec.SerialNo,
                    Font = new Font("Consolas", 10.5f, FontStyle.Bold),
                    ForeColor = ColTextDark,
                    Location = new Point(74, 11),
                    Size = new Size(242, 22),
                    AutoEllipsis = true
                };

                Label lblStatus = new Label
                {
                    Text = L(rec.Status),
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Regular),
                    ForeColor = ColTextDark,
                    Location = new Point(334, 10),
                    Size = new Size(192, 22),
                    AutoEllipsis = true
                };

                Button btnEdit = new Button
                {
                    Text = T("Düzelt", "Edit"),
                    Location = new Point(542, 7),
                    Size = new Size(56, 28),
                    BackColor = ColSurfaceAlt,
                    ForeColor = ColTextDark,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnEdit.FlatAppearance.BorderSize = 0;
                btnEdit.Click += (s, e) => StartEditRow(rec);

                Button btnDel = new Button
                {
                    Text = T("Sil", "Del"),
                    Location = new Point(602, 7),
                    Size = new Size(38, 28),
                    BackColor = ColDangerBg,
                    ForeColor = ColDanger,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 7.8f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnDel.FlatAppearance.BorderSize = 0;
                btnDel.Click += (s, e) => DeleteRow(rec);

                row.Controls.AddRange(new Control[] { lblNo, lblSerial, lblStatus, btnEdit, btnDel });
                tableRowsPanel.Controls.Add(row);
            }

            tableRowsPanel.ResumeLayout();
        }
    }

    // =========================================================================
    // ADD PRODUCT TO ROOM DIALOG
    // =========================================================================
    public class AddProductToRoomDialog : Form
    {
        private readonly InventoryStore store;
        private readonly RoomData currentRoom;

        private TextBox txtSearch;
        private SmoothFlowPanel existingProductsPanel;
        private TextBox txtNewName;
        private NumericUpDown numNewQty;
        private PictureBox picNewPreview;
        private string newPhotoBase64 = null;

        private bool IsEN => store.Language == "en";
        private string T(string tr, string en) => IsEN ? en : tr;
        private string L(string raw) => AppHelper.LocalizeText(raw, IsEN);

        private Color ColPrimary => AppHelper.GetPrimaryColor(store.ColorTheme, store.DarkMode);
        private Color ColPrimaryFore => AppHelper.GetPrimaryForeColor(store.ColorTheme, store.DarkMode);
        private Color ColSecondary => AppHelper.GetSecondaryColor(store.ColorTheme, store.DarkMode);
        private Color ColSecondaryFore => AppHelper.GetSecondaryForeColor(store.ColorTheme, store.DarkMode);
        private Color ColPrimarySoft => AppHelper.GetPrimarySoftBg(store.ColorTheme, store.DarkMode);
        private Color ColBg => AppHelper.GetBgColor(store.ColorTheme, store.DarkMode);
        private Color ColCard => AppHelper.GetCardColor(store.ColorTheme, store.DarkMode);
        private Color ColTextDark => store.DarkMode ? Color.FromArgb(248, 250, 252) : Color.FromArgb(15, 23, 42);
        private Color ColTextMuted => store.DarkMode ? Color.FromArgb(161, 161, 170) : Color.FromArgb(82, 82, 91);
        private Color ColBorder => AppHelper.GetBorderColor(store.ColorTheme, store.DarkMode);

        public AddProductToRoomDialog(InventoryStore store, RoomData currentRoom)
        {
            this.store = store;
            this.currentRoom = currentRoom;

            this.Text = store.IsLaptopMode
                ? T($"Odaya Laptop Ekle — {currentRoom.Name}", $"Add Laptop to Room — {currentRoom.Name}")
                : T($"Odaya Ürün Ekle — {currentRoom.Name}", $"Add Product to Room — {currentRoom.Name}");
            this.Size = new Size(680, 700);
            this.StartPosition = FormStartPosition.CenterParent;
            this.FormBorderStyle = FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.MinimizeBox = false;
            this.BackColor = ColCard;
            this.ForeColor = ColTextDark;
            this.Font = new Font("Segoe UI", 9.5f);

            BuildDialogUI();
            RenderExistingProductsList();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            AppHelper.ApplyWindowTitleBarTheme(this, store.DarkMode);
        }

        private void BuildDialogUI()
        {
            bool isLap = store.IsLaptopMode;
            Label lblHeader = new Label
            {
                Text = isLap ? T("1) Laptop Havuzundan Model Seçin", "1) Select from Laptop Model Pool") : T("1) Daha Önce Eklenmiş Ürünlerden Seçin", "1) Select from Previously Added Products"),
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(18, 14),
                AutoSize = true
            };

            Label lblSearch = new Label
            {
                Text = isLap ? T("Laptop Ara:", "Search:") : T("Ürün Ara:", "Search:"),
                ForeColor = ColTextMuted,
                Location = new Point(18, 46),
                AutoSize = true
            };

            txtSearch = new TextBox
            {
                Location = new Point(105, 43),
                Size = new Size(535, 28),
                BackColor = ColBg,
                ForeColor = ColTextDark,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Segoe UI", 10f)
            };
            txtSearch.TextChanged += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(txtSearch.Text))
                    txtNewName.Text = txtSearch.Text.Trim();
                RenderExistingProductsList();
            };

            existingProductsPanel = new SmoothFlowPanel
            {
                Location = new Point(18, 78),
                Size = new Size(624, 340),
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = ColBg,
                BorderStyle = BorderStyle.FixedSingle
            };

            Panel newProdBox = new Panel
            {
                Location = new Point(18, 432),
                Size = new Size(624, 210),
                BackColor = ColPrimarySoft
            };

            Label lblNewTitle = new Label
            {
                Text = isLap ? T("2) Listede Yok mu? Yeni Laptop Modeli Oluştur ve Ekle", "2) Not in List? Create New Laptop Model & Add") : T("2) Listede Yok mu? Yeni Ürün Oluştur ve Bu Odaya Ekle", "2) Not in List? Create New Product & Add to Room"),
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                ForeColor = ColTextDark,
                Location = new Point(14, 10),
                AutoSize = true
            };

            Label lblNewName = new Label { Text = isLap ? T("Yeni Laptop Model Adı *", "New Laptop Model *") : T("Yeni Ürün Adı *", "New Product Name *"), Location = new Point(14, 42), AutoSize = true, ForeColor = ColTextDark, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            txtNewName = new TextBox { Location = new Point(14, 64), Size = new Size(340, 28), BackColor = ColBg, ForeColor = ColTextDark, BorderStyle = BorderStyle.FixedSingle, Font = new Font("Segoe UI", 10f) };

            Label lblNewQty = new Label { Text = T("Başlangıç Adedi", "Initial Qty"), Location = new Point(370, 42), AutoSize = true, ForeColor = ColTextDark, Font = new Font("Segoe UI", 9f, FontStyle.Bold) };
            numNewQty = new NumericUpDown
            {
                Location = new Point(370, 64),
                Size = new Size(110, 28),
                Minimum = 0,
                Maximum = 100000,
                Value = 1,
                BackColor = ColBg,
                ForeColor = ColTextDark,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold)
            };

            picNewPreview = new PictureBox
            {
                Location = new Point(505, 22),
                Size = new Size(100, 100),
                BackColor = Color.White,
                SizeMode = PictureBoxSizeMode.Zoom,
                BorderStyle = BorderStyle.FixedSingle
            };

            Button btnPickPhoto = new Button
            {
                Text = T("Ürün Fotoğrafı Seç", "Choose Product Photo"),
                Location = new Point(14, 104),
                Size = new Size(255, 34),
                BackColor = ColCard,
                ForeColor = ColTextDark,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 8.8f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnPickPhoto.FlatAppearance.BorderColor = ColBorder;
            btnPickPhoto.Click += (s, e) =>
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = T("Fotoğraf Seç", "Choose Photo");
                    ofd.Filter = "Images|*.jpg;*.jpeg;*.png;*.bmp;*.gif";
                    if (ofd.ShowDialog(this) == DialogResult.OK)
                    {
                        try
                        {
                            newPhotoBase64 = AppHelper.LoadAndResizeImageToBase64(ofd.FileName);
                            byte[] bytes = Convert.FromBase64String(newPhotoBase64);
                            using (var ms = new MemoryStream(bytes))
                            {
                                picNewPreview.Image = new Bitmap(Image.FromStream(ms));
                            }
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show(ex.Message);
                        }
                    }
                }
            };

            Button btnCreateAndAdd = new Button
            {
                Text = isLap ? T("+ Yeni Laptop Modelini Oluştur ve Odaya Ekle", "+ Create New Laptop Model & Add to Room") : T("+ Yeni Ürünü Oluştur ve Odaya Ekle", "+ Create New Product & Add to Room"),
                Location = new Point(14, 152),
                Size = new Size(595, 42),
                BackColor = ColPrimary,
                ForeColor = ColPrimaryFore,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnCreateAndAdd.FlatAppearance.BorderSize = 0;
            btnCreateAndAdd.Click += (s, e) => CreateNewProductAndAddToRoom();

            newProdBox.Controls.AddRange(new Control[]
            {
                lblNewTitle, lblNewName, txtNewName, lblNewQty, numNewQty,
                picNewPreview, btnPickPhoto, btnCreateAndAdd
            });

            this.Controls.AddRange(new Control[] { lblHeader, lblSearch, txtSearch, existingProductsPanel, newProdBox });
        }

        private void RenderExistingProductsList()
        {
            existingProductsPanel.SuspendLayout();
            foreach (Control c in existingProductsPanel.Controls) c.Dispose();
            existingProductsPanel.Controls.Clear();

            string q = (txtSearch.Text ?? "").Trim().ToLowerInvariant();
            var matched = store.CurrentProducts
                .Where(p => p.Name.ToLowerInvariant().Contains(q) || L(p.Name).ToLowerInvariant().Contains(q))
                .ToList();

            foreach (var prod in matched)
            {
                bool inThisRoom = currentRoom.HasProduct(prod.Id);
                int qtyInThisRoom = currentRoom.GetQuantity(prod.Id);

                var otherRooms = store.CurrentRooms
                    .Where(r => r.Id != currentRoom.Id && r.HasProduct(prod.Id))
                    .Select(r => $"{r.Name} ({r.GetQuantity(prod.Id)})")
                    .ToList();

                Panel row = new Panel
                {
                    Size = new Size(594, 64),
                    BackColor = ColCard,
                    Margin = new Padding(4, 3, 4, 3)
                };
                row.Paint += (s, e) =>
                {
                    using (Pen p = new Pen(inThisRoom ? ColSecondary : ColBorder, 1))
                        e.Graphics.DrawRectangle(p, 0, 0, row.Width - 1, row.Height - 1);
                };

                PictureBox pic = new PictureBox
                {
                    Location = new Point(8, 7),
                    Size = new Size(50, 50),
                    BackColor = Color.White,
                    SizeMode = PictureBoxSizeMode.Zoom
                };
                Image img = AppHelper.GetProductImage(prod);
                if (img != null) pic.Image = img;

                Label lblName = new Label
                {
                    Text = L(prod.Name),
                    Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                    ForeColor = ColTextDark,
                    Location = new Point(68, 10),
                    Size = new Size(340, 22),
                    AutoEllipsis = true
                };

                string subInfo = otherRooms.Count > 0
                    ? T("Diğer odalar: ", "Other rooms: ") + string.Join(", ", otherRooms)
                    : T("Başka odada yok", "Not in other rooms");
                if (inThisRoom)
                    subInfo = T($"Odada mevcut ({qtyInThisRoom}) • ", $"In room ({qtyInThisRoom}) • ") + subInfo;

                Label lblSub = new Label
                {
                    Text = subInfo,
                    Font = new Font("Segoe UI", 8.2f),
                    ForeColor = inThisRoom ? ColSecondary : ColTextMuted,
                    Location = new Point(68, 34),
                    Size = new Size(350, 18),
                    AutoEllipsis = true
                };

                Button btnPick = new Button
                {
                    Text = inThisRoom ? T("+ 1 Ekle", "+ Add 1") : T("+ Odaya Ekle", "+ Add to Room"),
                    Location = new Point(445, 14),
                    Size = new Size(135, 36),
                    BackColor = inThisRoom ? ColSecondary : ColPrimary,
                    ForeColor = inThisRoom ? ColSecondaryFore : ColPrimaryFore,
                    FlatStyle = FlatStyle.Flat,
                    Font = new Font("Segoe UI", 9f, FontStyle.Bold),
                    Cursor = Cursors.Hand
                };
                btnPick.FlatAppearance.BorderSize = 0;
                btnPick.Click += (s, e) =>
                {
                    int current = currentRoom.GetQuantity(prod.Id);
                    currentRoom.SetQuantity(prod.Id, inThisRoom ? current + 1 : 1);
                    AppHelper.SaveStore(store);
                    RenderExistingProductsList();
                };

                row.Controls.AddRange(new Control[] { pic, lblName, lblSub, btnPick });
                existingProductsPanel.Controls.Add(row);
            }

            existingProductsPanel.ResumeLayout();
        }

        private void CreateNewProductAndAddToRoom()
        {
            string name = (txtNewName.Text ?? "").Trim();
            if (string.IsNullOrEmpty(name)) return;

            int startQty = (int)numNewQty.Value;
            var existing = store.CurrentProducts.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                if (!string.IsNullOrEmpty(newPhotoBase64) && string.IsNullOrEmpty(existing.PhotoBase64))
                    existing.PhotoBase64 = newPhotoBase64;
                int current = currentRoom.GetQuantity(existing.Id);
                currentRoom.SetQuantity(existing.Id, current + startQty);
            }
            else
            {
                var newProd = new ProductItem
                {
                    Id = (store.IsLaptopMode ? "lp_" : "p_") + DateTime.Now.Ticks,
                    Name = name,
                    PhotoBase64 = newPhotoBase64
                };
                store.CurrentProducts.Insert(0, newProd);
                currentRoom.SetQuantity(newProd.Id, startQty);
            }

            AppHelper.SaveStore(store);
            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
