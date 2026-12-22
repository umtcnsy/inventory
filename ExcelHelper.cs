using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace EnvanterSayimApp
{
    public class ExcelImportResult
    {
        public int RoomsImported { get; set; }
        public int ProductsAdded { get; set; }
        public int CellEntriesUpdated { get; set; }
        public int SerialsImported { get; set; }
        public int SerialsUpdated { get; set; }
    }

    public static class ExcelHelper
    {
        // =====================================================================
        // 1. GERÇEK .XLSX EXPORT
        //    - GENEL ENVANTER: Tek sekme ("Envanter" matris — laptop içermez)
        //    - LAPTOP ENVANTERİ: 2 sekme ("Laptop_Seri_Nolar" + "Laptop_Matris")
        // =====================================================================
        public static void ExportToXlsx(InventoryStore store, string filePath)
        {
            AppHelper.SyncActivePageRooms(store);
            if (store.IsLaptopMode)
            {
                ExportLaptopsToXlsx(store, filePath);
                return;
            }

            bool isEn = store.Language == "en";
            string sheet1Name = SanitizeSheetName(isEn ? "Inventory" : "Envanter");
            string sheet2Name = SanitizeSheetName(isEn ? "Category_Summary" : "Kategori_Ozeti");

            // Sheet 1 (Matris): Room | Ürün 1 | Ürün 2 | ... (Kategoriye göre sıralı Genel Envanter)
            var products = (store.Products ?? new List<ProductItem>())
                .OrderBy(p => AppHelper.GetCategorySortOrder(AppHelper.GetProductCategory(p)))
                .ThenBy(p => AppHelper.GetProductCategory(p), StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => AppHelper.LocalizeText(p.Name, isEn), StringComparer.OrdinalIgnoreCase)
                .ToList();
            var rooms = (store.Rooms ?? new List<RoomData>()).ToList();
            var sheet1Rows = BuildMatrixRows(products, rooms, isEn);
            var sheet2Rows = BuildCategorySummaryRows(products, rooms, isEn);

            WriteXlsxSafely(filePath, zip =>
            {
                WriteZipText(zip, "[Content_Types].xml", BuildContentTypesXml());
                WriteZipText(zip, "_rels/.rels", BuildRootRelsXml());
                WriteZipText(zip, "xl/workbook.xml", BuildWorkbookXml(sheet1Name, sheet2Name));
                WriteZipText(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
                WriteZipText(zip, "xl/styles.xml", BuildStylesXml());
                WriteZipText(zip, "xl/worksheets/sheet1.xml", BuildWorksheetXml(sheet1Rows, new[] { 20.0 }, 18.0));
                WriteZipText(zip, "xl/worksheets/sheet2.xml", BuildWorksheetXml(sheet2Rows, new[] { 24.0, 16.0, 16.0, 56.0 }, 20.0));
            });
        }

        private static List<List<object>> BuildCategorySummaryRows(List<ProductItem> products, List<RoomData> rooms, bool isEn)
        {
            var rows = new List<List<object>>
            {
                new List<object>
                {
                    isEn ? "CATEGORY" : "KATEGORİ",
                    isEn ? "ITEM VARIETIES" : "ÜRÜN ÇEŞİDİ",
                    isEn ? "TOTAL QTY" : "TOPLAM ADET",
                    isEn ? "ITEMS BREAKDOWN" : "ÜRÜN DAĞILIMI"
                }
            };

            var groups = products
                .GroupBy(p => AppHelper.GetProductCategory(p), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => AppHelper.GetCategorySortOrder(g.Key))
                .ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var grp in groups)
            {
                var items = grp.ToList();
                int totalQty = items.Sum(p => rooms.Sum(r => r.GetQuantity(p.Id)));
                string breakdown = string.Join(", ", items.Select(p =>
                {
                    int q = rooms.Sum(r => r.GetQuantity(p.Id));
                    return $"{AppHelper.LocalizeText(p.Name, isEn)} ({q})";
                }));
                rows.Add(new List<object>
                {
                    AppHelper.LocalizeCategory(grp.Key, isEn),
                    items.Count,
                    totalQty,
                    breakdown
                });
            }

            return rows;
        }

        private static List<List<object>> BuildMatrixRows(List<ProductItem> products, List<RoomData> rooms, bool isEn)
        {
            var sheetRows = new List<List<object>>();
            var header = new List<object> { "Room" };
            foreach (var p in products)
                header.Add(AppHelper.LocalizeText(p.Name, isEn));
            sheetRows.Add(header);

            foreach (var room in rooms)
            {
                var row = new List<object> { room.Name ?? "" };
                foreach (var p in products)
                {
                    int qty = room.GetQuantity(p.Id);
                    row.Add(qty > 0 ? (object)qty : "");
                }
                sheetRows.Add(row);
            }
            return sheetRows;
        }

        // =====================================================================
        // 1B. LAPTOP ENVANTERİ TABLOSU İÇİN AYRI .XLSX VE .CSV EXPORT
        // =====================================================================
        public static void ExportLaptopsToXlsx(InventoryStore store, string filePath, RoomData filterRoom = null, ProductItem filterProduct = null)
        {
            AppHelper.SyncActivePageRooms(store);
            bool isEn = store.Language == "en";

            if (filterRoom != null || filterProduct != null)
            {
                var rowsSingle = BuildLaptopSheetRows(store, filterRoom, filterProduct);
                string sheetName = SanitizeSheetName(isEn ? "Laptop_List" : "Laptop_Listesi");
                WriteXlsxSafely(filePath, zip =>
                {
                    WriteZipText(zip, "[Content_Types].xml", BuildSingleSheetContentTypesXml());
                    WriteZipText(zip, "_rels/.rels", BuildRootRelsXml());
                    WriteZipText(zip, "xl/workbook.xml", BuildSingleSheetWorkbookXml(sheetName));
                    WriteZipText(zip, "xl/_rels/workbook.xml.rels", BuildSingleSheetWorkbookRelsXml());
                    WriteZipText(zip, "xl/styles.xml", BuildStylesXml());
                    WriteZipText(zip, "xl/worksheets/sheet1.xml", BuildWorksheetXml(rowsSingle, new[] { 20.0, 22.0, 8.0, 28.0, 22.0 }, 20.0));
                });
                return;
            }

            // Tam Laptop Envanteri Tablosu: 1) Laptop_Envanteri + 2) Model_Ozeti
            string sheet1Name = SanitizeSheetName(isEn ? "Laptop_Inventory" : "Laptop_Envanteri");
            string sheet2Name = SanitizeSheetName(isEn ? "Model_Summary" : "Model_Ozeti");
            var tableRows = BuildLaptopTableRows(store);
            var summaryRows = BuildLaptopSummarySheetRows(store);

            WriteXlsxSafely(filePath, zip =>
            {
                WriteZipText(zip, "[Content_Types].xml", BuildContentTypesXml());
                WriteZipText(zip, "_rels/.rels", BuildRootRelsXml());
                WriteZipText(zip, "xl/workbook.xml", BuildWorkbookXml(sheet1Name, sheet2Name));
                WriteZipText(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
                WriteZipText(zip, "xl/styles.xml", BuildStylesXml());
                WriteZipText(zip, "xl/worksheets/sheet1.xml", BuildWorksheetXml(tableRows, new[] { 7.0, 24.0, 26.0, 24.0, 16.0, 26.0, 14.0 }, 18.0));
                WriteZipText(zip, "xl/worksheets/sheet2.xml", BuildWorksheetXml(summaryRows, new[] { 26.0, 12.0, 12.0, 14.0, 12.0, 18.0 }, 16.0));
            });
        }

        public static void ExportLaptopsToCsv(InventoryStore store, string filePath, RoomData filterRoom = null, ProductItem filterProduct = null)
        {
            AppHelper.SyncActivePageRooms(store);
            var rows = (filterRoom != null || filterProduct != null)
                ? BuildLaptopSheetRows(store, filterRoom, filterProduct)
                : BuildLaptopTableRows(store);
            var sb = new StringBuilder();
            foreach (var row in rows)
            {
                var cells = row.Select(v =>
                {
                    string s = v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture);
                    return $"\"{s.Replace("\"", "\"\"")}\"";
                });
                sb.AppendLine(string.Join(";", cells));
            }
            WriteTextSafely(filePath, sb.ToString(), new UTF8Encoding(true));
        }

        private static List<List<object>> BuildLaptopTableRows(InventoryStore store)
        {
            bool isEn = store.Language == "en";
            var rows = new List<List<object>>
            {
                new List<object>
                {
                    "NO",
                    isEn ? "BRAND / MODEL" : "MARKA / MODEL",
                    isEn ? "SERIAL NO" : "SERİ NO",
                    isEn ? "PERSON / ROOM" : "KİŞİ / ODA",
                    isEn ? "STATUS" : "DURUM",
                    isEn ? "NOTE" : "NOT",
                    isEn ? "DATE" : "TARİH"
                }
            };

            var records = store.LaptopRecords ?? new List<LaptopRecord>();
            if (records.Count == 0)
            {
                rows.Add(new List<object> { 1, "dell laptop", "", "", isEn ? "Active" : "Aktif", "", DateTime.Now.ToString("yyyy-MM-dd") });
                return rows;
            }

            for (int i = 0; i < records.Count; i++)
            {
                var r = records[i];
                rows.Add(new List<object>
                {
                    i + 1,
                    r.BrandModel ?? "",
                    r.SerialNo ?? "",
                    r.AssignedTo ?? "",
                    AppHelper.LocalizeText(r.Status ?? "Aktif", isEn),
                    r.Notes ?? "",
                    r.UpdatedAt ?? ""
                });
            }
            return rows;
        }

        private static List<List<object>> BuildLaptopSummarySheetRows(InventoryStore store)
        {
            bool isEn = store.Language == "en";
            var rows = new List<List<object>>
            {
                new List<object>
                {
                    isEn ? "BRAND / MODEL" : "MARKA / MODEL",
                    isEn ? "TOTAL" : "TOPLAM",
                    isEn ? "ACTIVE" : "AKTİF",
                    isEn ? "ASSIGNED" : "ZİMMETLİ",
                    isEn ? "IN STOCK" : "DEPODA",
                    isEn ? "BROKEN / SERVICE" : "ARIZALI / SERVİS"
                }
            };

            Func<string, string, bool> isCat = (raw, cat) =>
            {
                string s = (raw ?? "").Trim().ToLowerInvariant();
                if (cat == "active") return s == "aktif" || s == "active" || s == "çalışıyor" || s == "working";
                if (cat == "assigned") return s.Contains("zimmet") || s.Contains("assign") || s.Contains("kullanım");
                if (cat == "stock") return s.Contains("depo") || s.Contains("stock") || s.Contains("yedek");
                if (cat == "broken") return s.Contains("arız") || s.Contains("bozuk") || s.Contains("servis") || s.Contains("broken") || s.Contains("repair");
                return false;
            };

            var groups = (store.LaptopRecords ?? new List<LaptopRecord>())
                .GroupBy(r => string.IsNullOrWhiteSpace(r.BrandModel) ? "Laptop" : r.BrandModel.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

            foreach (var g in groups)
            {
                rows.Add(new List<object>
                {
                    g.Key,
                    g.Count(),
                    g.Count(x => isCat(x.Status, "active")),
                    g.Count(x => isCat(x.Status, "assigned")),
                    g.Count(x => isCat(x.Status, "stock")),
                    g.Count(x => isCat(x.Status, "broken"))
                });
            }
            return rows;
        }

        // =====================================================================
        // 1C. AYLIK KARŞILAŞTIRMA RAPORU .XLSX EXPORT
        // =====================================================================
        public static void ExportComparisonToXlsx(InventoryStore store, string page1Label, string page2Label, List<ComparisonRow> items, string filePath)
        {
            bool isEn = store.Language == "en";
            bool includeCat = !store.IsLaptopMode;
            string sheetName = SanitizeSheetName(isEn ? "Comparison" : "Karsilastirma");
            var header = new List<object> { isEn ? (includeCat ? "Product Name" : "Laptop Model") : (includeCat ? "Ürün Adı" : "Laptop Modeli") };
            if (includeCat) header.Add(isEn ? "Category" : "Kategori");
            header.Add(isEn ? $"{page1Label} Qty" : $"{page1Label} Miktarı");
            header.Add(isEn ? $"{page2Label} Qty" : $"{page2Label} Miktarı");
            header.Add(isEn ? "Diff (+/-)" : "Fark (+/-)");
            header.Add(isEn ? "Status" : "Durum");

            var rows = new List<List<object>> { header };

            foreach (var it in (items ?? new List<ComparisonRow>()))
            {
                string diffText = it.Diff > 0 ? "+" + it.Diff : it.Diff.ToString();
                var r = new List<object> { AppHelper.LocalizeText(it.ProductName, isEn) };
                if (includeCat) r.Add(AppHelper.LocalizeCategory(it.Category, isEn));
                r.Add(it.Qty1);
                r.Add(it.Qty2);
                r.Add(diffText);
                r.Add(AppHelper.GetComparisonStatusLabel(it.StatusCode, isEn));
                rows.Add(r);
            }

            double[] widths = includeCat
                ? new[] { 28.0, 18.0, 22.0, 22.0, 14.0, 16.0 }
                : new[] { 30.0, 24.0, 24.0, 14.0, 16.0 };

            WriteXlsxSafely(filePath, zip =>
            {
                WriteZipText(zip, "[Content_Types].xml", BuildSingleSheetContentTypesXml());
                WriteZipText(zip, "_rels/.rels", BuildRootRelsXml());
                WriteZipText(zip, "xl/workbook.xml", BuildSingleSheetWorkbookXml(sheetName));
                WriteZipText(zip, "xl/_rels/workbook.xml.rels", BuildSingleSheetWorkbookRelsXml());
                WriteZipText(zip, "xl/styles.xml", BuildStylesXml());
                WriteZipText(zip, "xl/worksheets/sheet1.xml", BuildWorksheetXml(rows, widths, 20.0));
            });
        }

        private static void WriteXlsxSafely(string filePath, Action<ZipArchive> populate)
        {
            try
            {
                string tmpPath = filePath + ".tmp_" + Guid.NewGuid().ToString("N").Substring(0, 6);
                using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    populate(zip);
                }

                if (File.Exists(filePath))
                    File.Delete(filePath);
                File.Move(tmpPath, filePath);
            }
            catch (IOException)
            {
                throw new IOException("Bu Excel dosyası şu anda başka bir programda (Excel'de) açık! Lütfen önce dosyayı kapatın veya farklı bir isimle kaydedin.");
            }
        }

        private static void WriteTextSafely(string filePath, string content, Encoding encoding)
        {
            try
            {
                File.WriteAllText(filePath, content, encoding);
            }
            catch (IOException)
            {
                throw new IOException("Bu dosya şu anda başka bir programda (Excel'de) açık! Lütfen önce dosyayı kapatın veya farklı bir isimle kaydedin.");
            }
        }

        private static List<List<object>> BuildLaptopSheetRows(InventoryStore store, RoomData filterRoom, ProductItem filterProduct)
        {
            bool isEn = store.Language == "en";
            var products = (store.LaptopProducts ?? new List<ProductItem>()).ToList();
            var rows = new List<List<object>>();
            rows.Add(new List<object>
            {
                "Room",
                "Laptop",
                "NO",
                isEn ? "SERIAL NO" : "SERİ NO",
                isEn ? "STATUS" : "DURUM"
            });

            var targetRooms = filterRoom != null ? new List<RoomData> { filterRoom } : (store.LaptopRooms ?? new List<RoomData>());
            bool anySerialWritten = false;

            foreach (var room in targetRooms)
            {
                if (room.Items == null) continue;
                foreach (var item in room.Items)
                {
                    if (filterProduct != null && item.ProductId != filterProduct.Id) continue;

                    var prod = products.FirstOrDefault(p => p.Id == item.ProductId);
                    if (prod == null) continue;

                    var serials = item.Serials ?? new List<SerialRecord>();
                    string prodLabel = AppHelper.LocalizeText(prod.Name, isEn);
                    int writtenForThis = 0;

                    if (serials.Count > 0)
                    {
                        for (int i = 0; i < serials.Count; i++)
                        {
                            rows.Add(new List<object>
                            {
                                room.Name ?? "",
                                prodLabel,
                                i + 1,
                                serials[i].SerialNo ?? "",
                                AppHelper.LocalizeText(serials[i].Status ?? "", isEn)
                            });
                            anySerialWritten = true;
                            writtenForThis++;
                        }
                    }

                    // Adet > kayıtlı seri no ise kullanıcının Excel'de rahat doldurması için kalan boş şablon satırlarını ekle
                    int targetRows = Math.Min(Math.Max(0, item.Quantity), 50);
                    if (targetRows > writtenForThis)
                    {
                        for (int k = writtenForThis + 1; k <= targetRows; k++)
                        {
                            rows.Add(new List<object>
                            {
                                room.Name ?? "",
                                prodLabel,
                                k,
                                "",
                                isEn ? "Active" : "Aktif"
                            });
                        }
                    }
                }
            }

            // Hiç satır yoksa kullanıcıya hazır örnek başlık altı boş şablon satırı bırak
            if (!anySerialWritten && rows.Count == 1)
            {
                string defaultRoom = filterRoom != null ? filterRoom.Name : (store.LaptopRooms?.FirstOrDefault()?.Name ?? "inventory");
                string defaultProd = filterProduct != null ? AppHelper.LocalizeText(filterProduct.Name, isEn) : (products.FirstOrDefault() != null ? AppHelper.LocalizeText(products[0].Name, isEn) : "dell laptop");
                rows.Add(new List<object> { defaultRoom, defaultProd, 1, "", isEn ? "Active" : "Aktif" });
            }

            return rows;
        }

        private static string SanitizeSheetName(string name)
        {
            string s = string.IsNullOrWhiteSpace(name) ? "Sheet1" : name.Trim();
            foreach (char bad in new[] { '\\', '/', '?', '*', '[', ']', ':' })
                s = s.Replace(bad, '_');
            if (s.Length > 31) s = s.Substring(0, 31);
            return s;
        }

        private static void WriteZipText(ZipArchive zip, string entryName, string content)
        {
            var entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
            using (var sw = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
            {
                sw.Write(content);
            }
        }

        private static string BuildContentTypesXml()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>
  <Override PartName=""/xl/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml""/>
  <Override PartName=""/xl/worksheets/sheet1.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>
  <Override PartName=""/xl/worksheets/sheet2.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>
</Types>";
        }

        private static string BuildRootRelsXml()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"" Target=""xl/workbook.xml""/>
</Relationships>";
        }

        private static string BuildWorkbookXml(string sheet1Name, string sheet2Name)
        {
            return $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">
  <sheets>
    <sheet name=""{XmlEscape(sheet1Name)}"" sheetId=""1"" r:id=""rId1""/>
    <sheet name=""{XmlEscape(sheet2Name)}"" sheetId=""2"" r:id=""rId2""/>
  </sheets>
</workbook>";
        }

        private static string BuildWorkbookRelsXml()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet1.xml""/>
  <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet2.xml""/>
  <Relationship Id=""rId3"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>
</Relationships>";
        }

        private static string BuildSingleSheetContentTypesXml()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Types xmlns=""http://schemas.openxmlformats.org/package/2006/content-types"">
  <Default Extension=""rels"" ContentType=""application/vnd.openxmlformats-package.relationships+xml""/>
  <Default Extension=""xml"" ContentType=""application/xml""/>
  <Override PartName=""/xl/workbook.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml""/>
  <Override PartName=""/xl/styles.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml""/>
  <Override PartName=""/xl/worksheets/sheet1.xml"" ContentType=""application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml""/>
</Types>";
        }

        private static string BuildSingleSheetWorkbookXml(string sheetName)
        {
            return $@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<workbook xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"" xmlns:r=""http://schemas.openxmlformats.org/officeDocument/2006/relationships"">
  <sheets>
    <sheet name=""{XmlEscape(sheetName)}"" sheetId=""1"" r:id=""rId1""/>
  </sheets>
</workbook>";
        }

        private static string BuildSingleSheetWorkbookRelsXml()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<Relationships xmlns=""http://schemas.openxmlformats.org/package/2006/relationships"">
  <Relationship Id=""rId1"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"" Target=""worksheets/sheet1.xml""/>
  <Relationship Id=""rId2"" Type=""http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"" Target=""styles.xml""/>
</Relationships>";
        }

        private static string BuildStylesXml()
        {
            return @"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>
<styleSheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">
  <fonts count=""2"">
    <font><sz val=""11""/><name val=""Calibri""/></font>
    <font><b/><sz val=""11""/><color rgb=""FFFFFFFF""/><name val=""Calibri""/></font>
  </fonts>
  <fills count=""3"">
    <fill><patternFill patternType=""none""/></fill>
    <fill><patternFill patternType=""gray125""/></fill>
    <fill><patternFill patternType=""solid""><fgColor rgb=""FF18181B""/><bgColor indexed=""64""/></patternFill></fill>
  </fills>
  <borders count=""2"">
    <border><left/><right/><top/><bottom/><diagonal/></border>
    <border>
      <left style=""thin""><color rgb=""FFD4D4D8""/></left>
      <right style=""thin""><color rgb=""FFD4D4D8""/></right>
      <top style=""thin""><color rgb=""FFD4D4D8""/></top>
      <bottom style=""thin""><color rgb=""FFD4D4D8""/></bottom>
      <diagonal/>
    </border>
  </borders>
  <cellStyleXfs count=""1""><xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/></cellStyleXfs>
  <cellXfs count=""3"">
    <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0""/>
    <xf numFmtId=""0"" fontId=""1"" fillId=""2"" borderId=""1"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyBorder=""1"" applyAlignment=""1"">
      <alignment horizontal=""left"" vertical=""center""/>
    </xf>
    <xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""1"" xfId=""0"" applyBorder=""1"" applyAlignment=""1"">
      <alignment vertical=""center""/>
    </xf>
  </cellXfs>
</styleSheet>";
        }

        private static string BuildWorksheetXml(List<List<object>> rows, double[] fixedWidths, double defaultWidth)
        {
            int maxCols = Math.Max(1, rows.Count > 0 ? rows.Max(r => r.Count) : 1);
            var sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""UTF-8"" standalone=""yes""?>");
            sb.AppendLine(@"<worksheet xmlns=""http://schemas.openxmlformats.org/spreadsheetml/2006/main"">");

            sb.AppendLine("  <cols>");
            for (int c = 1; c <= maxCols; c++)
            {
                double w = (fixedWidths != null && c - 1 < fixedWidths.Length) ? fixedWidths[c - 1] : defaultWidth;
                sb.AppendLine($@"    <col min=""{c}"" max=""{c}"" width=""{w.ToString(CultureInfo.InvariantCulture)}"" customWidth=""1""/>");
            }
            sb.AppendLine("  </cols>");

            sb.AppendLine("  <sheetData>");
            for (int rIdx = 0; rIdx < rows.Count; rIdx++)
            {
                int excelRow = rIdx + 1;
                string styleIdx = (rIdx == 0) ? "1" : "2";
                string rowHeight = (rIdx == 0) ? @" ht=""24"" customHeight=""1""" : @" ht=""20"" customHeight=""1""";
                sb.AppendLine($@"    <row r=""{excelRow}""{rowHeight}>");

                var row = rows[rIdx];
                for (int cIdx = 0; cIdx < row.Count; cIdx++)
                {
                    object val = row[cIdx];
                    string colRef = ColumnIndexToLetter(cIdx) + excelRow;
                    if (val == null || (val is string sVal && string.IsNullOrEmpty(sVal)))
                    {
                        sb.AppendLine($@"      <c r=""{colRef}"" s=""{styleIdx}""/>");
                    }
                    else if (val is int || val is long || val is double)
                    {
                        sb.AppendLine($@"      <c r=""{colRef}"" s=""{styleIdx}""><v>{Convert.ToString(val, CultureInfo.InvariantCulture)}</v></c>");
                    }
                    else
                    {
                        sb.AppendLine($@"      <c r=""{colRef}"" t=""inlineStr"" s=""{styleIdx}""><is><t xml:space=""preserve"">{XmlEscape(val.ToString())}</t></is></c>");
                    }
                }
                sb.AppendLine("    </row>");
            }
            sb.AppendLine("  </sheetData>");
            sb.AppendLine("</worksheet>");
            return sb.ToString();
        }

        private static string ColumnIndexToLetter(int zeroBasedCol)
        {
            int dividend = zeroBasedCol + 1;
            string colName = "";
            while (dividend > 0)
            {
                int modulo = (dividend - 1) % 26;
                colName = Convert.ToChar('A' + modulo) + colName;
                dividend = (dividend - modulo) / 26;
            }
            return colName;
        }

        private static int CellRefToColIndex(string cellRef)
        {
            if (string.IsNullOrEmpty(cellRef)) return 0;
            int col = 0;
            foreach (char ch in cellRef)
            {
                if (char.IsLetter(ch))
                    col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
                else
                    break;
            }
            return Math.Max(0, col - 1);
        }

        private static string XmlEscape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char ch in s)
            {
                // Geçersiz XML 1.0 kontrol karakterlerini temizle
                if (ch < 0x20 && ch != '\t' && ch != '\r' && ch != '\n') continue;
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&apos;"); break;
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        // =====================================================================
        // 2. GERÇEK .XLSX / .XLSM / .XLS / .CSV IMPORT
        //    - GENEL ENVANTER: Sadece Genel Envanter (Matris / Ters Matris / Detay; laptop seri no sayfasını ayırır)
        //    - LAPTOP ENVANTERİ: Laptop Seri No + Laptop Matris/Detay tam destekli
        // =====================================================================
        public static ExcelImportResult ImportFromExcelOrCsv(InventoryStore store, string filePath, bool replaceExistingRooms)
        {
            AppHelper.SyncActivePageRooms(store);
            if (store.IsLaptopMode)
            {
                return ImportLaptopTableFromExcelOrCsv(store, filePath, replaceExistingRooms);
            }

            var allSheets = ReadAnySpreadsheetSheets(filePath);
            if (allSheets.Count == 0)
                throw new Exception("Dosyada okunabilir veri bulunamadı.");

            // Güvenli değiştirme: önce yedeğini al; hiçbir satır işlenemezse mevcut odaları kaybetme!
            var backupRooms = replaceExistingRooms ? AppHelper.CloneRooms(store.Rooms, false) : null;
            if (replaceExistingRooms)
                store.Rooms.Clear();

            var result = new ExcelImportResult();
            var allTouchedRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool sawOnlySerialSheet = false;

            foreach (var sheetRows in allSheets)
            {
                if (sheetRows == null || sheetRows.Count < 2) continue;

                int headerRowIdx = FindBestHeaderRow(sheetRows);
                if (headerRowIdx < 0 || headerRowIdx >= sheetRows.Count - 1) continue;

                var header = sheetRows[headerRowIdx].Select(h => CleanCell(h)).ToList();
                var normHeader = header.Select(NormalizeHeader).ToList();
                if (normHeader.Count(h => !string.IsNullOrEmpty(h)) < 2) continue;

                int serialColIdx = FindSerialColumnIndex(normHeader);
                int detailQtyColIdx = FindQuantityColumnIndex(normHeader);
                int detailProdColIdx = FindProductColumnIndex(normHeader);
                int detailRoomColIdx = FindRoomColumnIndex(normHeader);

                // Kategori_Ozeti / Category_Summary özet sekmesini oda olarak içe aktarma!
                string firstColNorm = normHeader.FirstOrDefault(h => !string.IsNullOrEmpty(h)) ?? "";
                if ((firstColNorm == "KATEGORI" || firstColNorm == "CATEGORY") && detailRoomColIdx < 0)
                    continue;

                if (detailRoomColIdx >= 0 && detailProdColIdx >= 0 && detailQtyColIdx >= 0)
                {
                    ImportDetailSheet(store, sheetRows, headerRowIdx, normHeader, detailRoomColIdx, detailProdColIdx, detailQtyColIdx, result, allTouchedRooms, false);
                }
                else if (serialColIdx >= 0)
                {
                    // Genel Envanter'de Laptop Seri No sekmesini karıştırma!
                    sawOnlySerialSheet = true;
                }
                else if (IsTransposedProductMatrix(normHeader))
                {
                    ImportTransposedMatrixSheet(store, sheetRows, headerRowIdx, header, normHeader, result, allTouchedRooms, false);
                }
                else
                {
                    ImportMatrixSheet(store, sheetRows, headerRowIdx, header, normHeader, result, allTouchedRooms, false);
                }
            }

            result.RoomsImported = allTouchedRooms.Count;

            if (result.RoomsImported == 0 && result.CellEntriesUpdated == 0 && result.SerialsImported == 0 && result.SerialsUpdated == 0)
            {
                if (replaceExistingRooms && backupRooms != null)
                {
                    store.Rooms.Clear();
                    store.Rooms.AddRange(backupRooms);
                }
                if (sawOnlySerialSheet)
                {
                    throw new Exception(store.Language == "en"
                        ? "This file is a Laptop Serial List. Please switch to 'Laptop Inventory' at the top and click 'Import Laptop Excel'."
                        : "Bu dosya bir Laptop Seri No listesi! Yüklemek için üstten 'Laptop Envanteri' bölümüne geçip 'Laptop Excel Yükle' butonunu kullanın.");
                }
                throw new Exception("Dosyada içe aktarılacak oda/ürün satırı bulunamadı.\n\nDesteklenen formatlar:\n• Matris: Room | ürün1 | ürün2 ...\n• Liste: Room | Product | Quantity");
            }

            AppHelper.SyncActivePageRooms(store);
            return result;
        }

        private static int FindBestHeaderRow(List<List<string>> rows)
        {
            int limit = Math.Min(rows.Count, 12);
            int fallbackMultiCol = -1;

            for (int r = 0; r < limit; r++)
            {
                var row = rows[r];
                if (row == null) continue;
                var norm = row.Select(h => NormalizeHeader(CleanCell(h))).ToList();
                int nonEmpty = norm.Count(x => !string.IsNullOrEmpty(x));
                if (nonEmpty < 2) continue;

                if (fallbackMultiCol < 0) fallbackMultiCol = r;

                if (FindSerialColumnIndex(norm) >= 0) return r;
                if (FindRoomColumnIndex(norm) >= 0) return r;
                if (FindProductColumnIndex(norm) >= 0 && (FindQuantityColumnIndex(norm) >= 0 || nonEmpty >= 2)) return r;
            }
            return fallbackMultiCol;
        }

        private static int FindSerialColumnIndex(List<string> normHeader)
        {
            return normHeader.FindIndex(h =>
                h == "SERI NO" || h == "SERIAL NO" || h == "SERIAL" ||
                h == "SERI NUMARASI" || h == "SERIAL NUMBER" || h == "SN" ||
                h == "SERINO" || h == "SERIALNO");
        }

        private static int FindRoomColumnIndex(List<string> normHeader)
        {
            return normHeader.FindIndex(h =>
                h == "ROOM" || h == "ODA" || h == "ODA ADI" || h == "BOLUM" || h == "LOCATION" || h == "LOKASYON");
        }

        private static int FindProductColumnIndex(List<string> normHeader)
        {
            return normHeader.FindIndex(h =>
                h == "PRODUCT" || h == "PRODUCT NAME" || h == "URUN" || h == "URUN ADI" ||
                h == "ITEM" || h == "ITEM NAME" || h == "MALZEME" || h == "ESYA");
        }

        private static int FindQuantityColumnIndex(List<string> normHeader)
        {
            return normHeader.FindIndex(h =>
                h == "QUANTITY" || h == "QTY" || h == "ADET" || h == "MIKTAR" || h == "SAYI" || h == "COUNT");
        }

        private static bool IsTransposedProductMatrix(List<string> normHeader)
        {
            int firstNonEmpty = normHeader.FindIndex(h => !string.IsNullOrEmpty(h));
            if (firstNonEmpty < 0) return false;
            string first = normHeader[firstNonEmpty];
            return first == "PRODUCT" || first == "PRODUCT NAME" || first == "URUN" || first == "URUN ADI" ||
                   first == "ITEM" || first == "ITEM NAME" || first == "MALZEME" || first == "ESYA";
        }

        private static void ImportDetailSheet(
            InventoryStore store,
            List<List<string>> rows,
            int headerRowIdx,
            List<string> normHeader,
            int roomColIdx,
            int prodColIdx,
            int qtyColIdx,
            ExcelImportResult result,
            HashSet<string> touchedRooms,
            bool useLaptopBucket)
        {
            int noteColIdx = normHeader.FindIndex(h => h == "NOTE" || h == "ACIKLAMA" || h == "NOT");
            int catColIdx = normHeader.FindIndex(h => h == "KATEGORI" || h == "CATEGORY" || h == "TUR" || h == "TYPE");
            int serialListColIdx = normHeader.FindIndex(h =>
                h.Contains("SERI NO TABLOSU") || h.Contains("SERIAL TABLE") || h == "SERI NOLAR" || h == "SERIALS");

            for (int r = headerRowIdx + 1; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row == null) continue;

                string roomName = roomColIdx < row.Count ? CleanCell(row[roomColIdx]) : "";
                string prodName = prodColIdx < row.Count ? CleanCell(row[prodColIdx]) : "";
                string qtyText = qtyColIdx < row.Count ? CleanCell(row[qtyColIdx]) : "";

                if (string.IsNullOrWhiteSpace(roomName) || string.IsNullOrWhiteSpace(prodName)) continue;

                string normRoom = NormalizeHeader(roomName);
                if (normRoom == "ROOM" || normRoom == "ODA" || normRoom.StartsWith("GENEL TOPLAM") || normRoom == "TOTAL" || normRoom == "TOPLAM")
                    continue;

                var room = FindOrCreateRoom(store, roomName, useLaptopBucket);
                if (noteColIdx >= 0 && noteColIdx < row.Count)
                {
                    string note = CleanCell(row[noteColIdx]);
                    if (!string.IsNullOrWhiteSpace(note) && string.IsNullOrWhiteSpace(room.Note))
                        room.Note = note;
                }
                touchedRooms.Add(room.Id);

                var prod = FindOrCreateProduct(store, prodName, result, useLaptopBucket);
                if (!useLaptopBucket && catColIdx >= 0 && catColIdx < row.Count)
                {
                    string catVal = CleanCell(row[catColIdx]);
                    if (!string.IsNullOrWhiteSpace(catVal))
                        prod.Category = AppHelper.NormalizeCategory(catVal, prod.Name);
                }

                if (TryParseQuantity(qtyText, out int qty))
                {
                    if (qty > 0 || room.HasProduct(prod.Id))
                    {
                        room.SetQuantity(prod.Id, qty);
                        result.CellEntriesUpdated++;
                    }
                }

                // Eğer Laptop Envanterindeysek ve "Serial Table (#1 SN-01 [Aktif] | #2 ...)" sütunu varsa onu da işle
                if (useLaptopBucket && serialListColIdx >= 0 && serialListColIdx < row.Count)
                {
                    string rawSerials = CleanCell(row[serialListColIdx]);
                    if (!string.IsNullOrWhiteSpace(rawSerials))
                    {
                        foreach (var chunk in rawSerials.Split('|'))
                        {
                            string part = chunk.Trim();
                            if (string.IsNullOrWhiteSpace(part)) continue;
                            part = Regex.Replace(part, @"^#\d+\s*", "");
                            string st = store.Language == "en" ? "Active" : "Aktif";
                            var m = Regex.Match(part, @"^(.*?)\s*[\[\(]([^\]\)]+)[\]\)]\s*$");
                            string sNo = part;
                            if (m.Success)
                            {
                                sNo = m.Groups[1].Value.Trim();
                                st = m.Groups[2].Value.Trim();
                            }
                            if (!string.IsNullOrWhiteSpace(sNo))
                                UpsertSerial(room, prod, sNo, st, result, touchedRooms);
                        }
                    }
                }
            }
        }

        private static void ImportTransposedMatrixSheet(
            InventoryStore store,
            List<List<string>> rows,
            int headerRowIdx,
            List<string> header,
            List<string> normHeader,
            ExcelImportResult result,
            HashSet<string> touchedRooms,
            bool useLaptopBucket)
        {
            int prodColIdx = normHeader.FindIndex(h => !string.IsNullOrEmpty(h));
            if (prodColIdx < 0) prodColIdx = 0;

            var colToRoom = new Dictionary<int, RoomData>();
            for (int c = prodColIdx + 1; c < header.Count; c++)
            {
                string rawRoom = CleanCell(header[c]);
                string nh = normHeader[c];
                if (string.IsNullOrWhiteSpace(rawRoom)) continue;
                if (nh == "TOTAL" || nh == "TOPLAM" || nh == "GENEL TOPLAM") continue;

                var room = FindOrCreateRoom(store, rawRoom, useLaptopBucket);
                colToRoom[c] = room;
                touchedRooms.Add(room.Id);
            }

            for (int r = headerRowIdx + 1; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row == null || prodColIdx >= row.Count) continue;
                string prodName = CleanCell(row[prodColIdx]);
                if (string.IsNullOrWhiteSpace(prodName)) continue;
                string np = NormalizeHeader(prodName);
                if (np == "TOTAL" || np == "TOPLAM" || np.StartsWith("GENEL TOPLAM")) continue;

                var prod = FindOrCreateProduct(store, prodName, result, useLaptopBucket);
                foreach (var kv in colToRoom)
                {
                    if (kv.Key >= row.Count) continue;
                    string cellText = CleanCell(row[kv.Key]);
                    if (string.IsNullOrEmpty(cellText)) continue;
                    if (TryParseQuantity(cellText, out int qty))
                    {
                        if (qty > 0 || kv.Value.HasProduct(prod.Id))
                        {
                            kv.Value.SetQuantity(prod.Id, qty);
                            result.CellEntriesUpdated++;
                        }
                    }
                }
            }
        }

        private static void ImportMatrixSheet(
            InventoryStore store,
            List<List<string>> rows,
            int headerRowIdx,
            List<string> header,
            List<string> normHeader,
            ExcelImportResult result,
            HashSet<string> touchedRooms,
            bool useLaptopBucket)
        {
            int roomColIdx = FindRoomColumnIndex(normHeader);
            if (roomColIdx < 0)
            {
                roomColIdx = normHeader.FindIndex(h => !string.IsNullOrEmpty(h));
                if (roomColIdx < 0) roomColIdx = 0;
            }

            // Oda sütunundan sonraki sütunlar ürün adlarıdır
            var colToProduct = new Dictionary<int, ProductItem>();
            for (int c = roomColIdx + 1; c < header.Count; c++)
            {
                string rawProdName = CleanCell(header[c]);
                string nh = c < normHeader.Count ? normHeader[c] : "";
                if (string.IsNullOrWhiteSpace(rawProdName)) continue;
                if (nh == "TOTAL" || nh == "TOPLAM" || nh == "GENEL TOPLAM") continue;

                var prod = FindOrCreateProduct(store, rawProdName, result, useLaptopBucket);
                colToProduct[c] = prod;
            }

            for (int r = headerRowIdx + 1; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row == null || roomColIdx >= row.Count) continue;

                string roomName = CleanCell(row[roomColIdx]);
                // Boş oda satırlarını atla
                if (string.IsNullOrWhiteSpace(roomName)) continue;

                string normRoom = NormalizeHeader(roomName);
                if (normRoom == "ROOM" || normRoom == "ODA" || normRoom == "ODA ADI" ||
                    normRoom.StartsWith("GENEL TOPLAM") || normRoom == "TOTAL" || normRoom == "TOPLAM")
                    continue;

                var room = FindOrCreateRoom(store, roomName, useLaptopBucket);
                touchedRooms.Add(room.Id);

                foreach (var kv in colToProduct)
                {
                    int colIdx = kv.Key;
                    var prod = kv.Value;
                    if (colIdx >= row.Count) continue;

                    string cellText = CleanCell(row[colIdx]);
                    if (string.IsNullOrEmpty(cellText)) continue;

                    if (TryParseQuantity(cellText, out int qty))
                    {
                        if (qty > 0 || room.HasProduct(prod.Id))
                        {
                            room.SetQuantity(prod.Id, qty);
                            result.CellEntriesUpdated++;
                        }
                    }
                }
            }
        }

        private static bool TryParseQuantity(string cellText, out int qty)
        {
            qty = 0;
            if (string.IsNullOrWhiteSpace(cellText)) return false;
            string s = cellText.Trim().Replace('\u00A0', ' ').Replace(" ", "");
            if (double.TryParse(s.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double dVal))
            {
                qty = Math.Max(0, (int)Math.Round(dVal));
                return true;
            }
            // "5 adet" / "12 pcs" gibi metinlerden baştaki sayıyı yakala
            var m = Regex.Match(cellText.Trim(), @"^(\d+(?:[.,]\d+)?)\s*(?:adet|pcs|unit|units|tane)?$", RegexOptions.IgnoreCase);
            if (m.Success && double.TryParse(m.Groups[1].Value.Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double d2))
            {
                qty = Math.Max(0, (int)Math.Round(d2));
                return true;
            }
            return false;
        }

        // =====================================================================
        // 2C. DOĞRUDAN LAPTOP ENVANTERİ TABLOSU (.XLSX / .XLSM / .XLS / .CSV) IMPORT
        //     Sütunlar: NO | MARKA / MODEL | SERİ NO | KİŞİ / ODA | DURUM | NOT | TARİH
        //     (Eski Room | Laptop | NO | SERİ NO | DURUM formatını da tam destekler!)
        // =====================================================================
        public static ExcelImportResult ImportLaptopTableFromExcelOrCsv(InventoryStore store, string filePath, bool replaceExisting)
        {
            AppHelper.SyncActivePageRooms(store);
            var allSheets = ReadAnySpreadsheetSheets(filePath);
            if (allSheets.Count == 0)
                throw new Exception("Dosyada okunabilir laptop verisi bulunamadı.");

            if (store.LaptopRecords == null) store.LaptopRecords = new List<LaptopRecord>();
            var backup = replaceExisting ? AppHelper.CloneLaptopRecords(store.LaptopRecords) : null;
            if (replaceExisting) store.LaptopRecords.Clear();

            var result = new ExcelImportResult();
            string today = DateTime.Now.ToString("yyyy-MM-dd");

            foreach (var sheetRows in allSheets)
            {
                if (sheetRows == null || sheetRows.Count < 2) continue;

                // İlk 12 satırda en iyi başlık satırını bul
                int headerRowIdx = -1;
                int limit = Math.Min(sheetRows.Count, 12);
                for (int r = 0; r < limit; r++)
                {
                    var norm = sheetRows[r].Select(h => NormalizeHeader(CleanCell(h))).ToList();
                    if (FindSerialColumnIndex(norm) >= 0 || FindLaptopModelColIndex(norm) >= 0)
                    {
                        // "Model_Ozeti" özet sekmesini atla (TOPLAM + AKTIF başlığı olan)
                        if (norm.Contains("TOPLAM") && norm.Contains("AKTIF")) { headerRowIdx = -2; break; }
                        if (norm.Contains("TOTAL") && norm.Contains("ACTIVE")) { headerRowIdx = -2; break; }
                        headerRowIdx = r;
                        break;
                    }
                }
                if (headerRowIdx == -2) continue;
                if (headerRowIdx < 0) headerRowIdx = FindBestHeaderRow(sheetRows);
                if (headerRowIdx < 0 || headerRowIdx >= sheetRows.Count - 1) continue;

                var normHeader = sheetRows[headerRowIdx].Select(h => NormalizeHeader(CleanCell(h))).ToList();
                if (normHeader.Count(h => !string.IsNullOrEmpty(h)) < 2) continue;

                int serialCol = FindSerialColumnIndex(normHeader);
                int modelCol = FindLaptopModelColIndex(normHeader);
                int assignedCol = FindLaptopAssignedColIndex(normHeader);
                int statusCol = normHeader.FindIndex(h => h == "DURUM" || h == "STATUS");
                int noteCol = normHeader.FindIndex(h => h == "NOT" || h == "NOTE" || h == "NOTES" || h == "ACIKLAMA" || h == "DESCRIPTION");
                int dateCol = normHeader.FindIndex(h => h == "TARIH" || h == "DATE" || h == "GUNCELLEME");

                if (serialCol < 0 && modelCol < 0) continue;

                for (int r = headerRowIdx + 1; r < sheetRows.Count; r++)
                {
                    var row = sheetRows[r];
                    if (row == null || row.Count == 0) continue;

                    string model = (modelCol >= 0 && modelCol < row.Count) ? CleanCell(row[modelCol]) : "";
                    string serial = (serialCol >= 0 && serialCol < row.Count) ? CleanCell(row[serialCol]) : "";
                    string assigned = (assignedCol >= 0 && assignedCol < row.Count) ? CleanCell(row[assignedCol]) : "";
                    string status = (statusCol >= 0 && statusCol < row.Count) ? CleanCell(row[statusCol]) : "";
                    string note = (noteCol >= 0 && noteCol < row.Count) ? CleanCell(row[noteCol]) : "";
                    string dt = (dateCol >= 0 && dateCol < row.Count) ? CleanCell(row[dateCol]) : "";

                    if (serial == "—" || serial == "-") serial = "";
                    if (assigned == "—" || assigned == "-") assigned = "";

                    // Boş satırları atla
                    if (string.IsNullOrWhiteSpace(model) && string.IsNullOrWhiteSpace(serial)) continue;
                    string nmCheck = NormalizeHeader(model);
                    if (nmCheck == "TOPLAM" || nmCheck == "TOTAL" || nmCheck == "MARKA / MODEL" || nmCheck == "BRAND / MODEL") continue;

                    if (string.IsNullOrWhiteSpace(model)) model = "Laptop";
                    if (string.IsNullOrWhiteSpace(status)) status = store.Language == "en" ? "Active" : "Aktif";
                    if (string.IsNullOrWhiteSpace(dt)) dt = today;

                    LaptopRecord existing = null;
                    if (!string.IsNullOrWhiteSpace(serial))
                    {
                        existing = store.LaptopRecords.FirstOrDefault(x =>
                            !string.IsNullOrWhiteSpace(x.SerialNo) &&
                            x.SerialNo.Trim().Equals(serial, StringComparison.OrdinalIgnoreCase));
                    }

                    if (existing != null)
                    {
                        existing.BrandModel = model;
                        if (!string.IsNullOrWhiteSpace(assigned)) existing.AssignedTo = assigned;
                        existing.Status = status;
                        if (!string.IsNullOrWhiteSpace(note)) existing.Notes = note;
                        existing.UpdatedAt = dt;
                        result.SerialsUpdated++;
                    }
                    else
                    {
                        store.LaptopRecords.Add(new LaptopRecord
                        {
                            Id = "lap_" + Guid.NewGuid().ToString("N").Substring(0, 10),
                            BrandModel = model,
                            SerialNo = serial,
                            AssignedTo = assigned,
                            Status = status,
                            Notes = note,
                            UpdatedAt = dt
                        });
                        result.SerialsImported++;
                    }
                }
            }

            if (result.SerialsImported == 0 && result.SerialsUpdated == 0)
            {
                if (replaceExisting && backup != null)
                {
                    store.LaptopRecords.Clear();
                    store.LaptopRecords.AddRange(backup);
                }
                throw new Exception("Dosyada içe aktarılacak laptop satırı bulunamadı.\n\nÖrnek sütunlar:\nNO | MARKA / MODEL | SERİ NO | KİŞİ / ODA | DURUM | NOT");
            }

            AppHelper.SyncActivePageRooms(store);
            return result;
        }

        private static int FindLaptopModelColIndex(List<string> normHeader)
        {
            return normHeader.FindIndex(h =>
                h == "MARKA / MODEL" || h == "MARKA/MODEL" || h == "BRAND / MODEL" || h == "BRAND/MODEL" ||
                h == "LAPTOP" || h == "LAPTOP MODEL" || h == "MODEL" || h == "MARKA" || h == "BRAND" ||
                h == "PC" || h == "BILGISAYAR" || h == "CIHAZ" || h == "DEVICE" ||
                h == "PRODUCT" || h == "URUN" || h == "URUN ADI");
        }

        private static int FindLaptopAssignedColIndex(List<string> normHeader)
        {
            return normHeader.FindIndex(h =>
                h == "KISI / ODA" || h == "KISI/ODA" || h == "PERSON / ROOM" || h == "PERSON/ROOM" ||
                h == "KISI" || h == "PERSON" || h == "KULLANICI" || h == "USER" || h == "OWNER" ||
                h == "ZIMMET" || h == "ZIMMETLI" || h == "ASSIGNED" || h == "ASSIGNED TO" ||
                h == "DEPARTMAN" || h == "DEPARTMENT" || h == "ROOM" || h == "ODA" || h == "ODA ADI" || h == "LOCATION" || h == "LOKASYON");
        }

        // =====================================================================
        // 2B. LAPTOP ENVANTERİ İÇİN AYRI .XLSX / .XLSM / .XLS / .CSV IMPORT
        //     (SERİ NO TABLOSU + LAPTOP MATRİS / DETAY TAM DESTEKLİ)
        // =====================================================================
        public static ExcelImportResult ImportLaptopsFromExcelOrCsv(
            InventoryStore store,
            string filePath,
            bool replaceExisting,
            RoomData targetRoom = null,
            ProductItem targetProduct = null)
        {
            AppHelper.SyncActivePageRooms(store);
            var allSheets = ReadAnySpreadsheetSheets(filePath);
            if (allSheets.Count == 0)
                throw new Exception("Dosyada okunabilir laptop verisi bulunamadı.");

            // Güvenli yedek (replace başarısız olursa geri yükle)
            var backupRooms = (replaceExisting && targetRoom == null && targetProduct == null)
                ? AppHelper.CloneRooms(store.LaptopRooms, false)
                : null;
            var backupSerials = (replaceExisting && targetRoom != null && targetProduct != null)
                ? targetRoom.GetSerials(targetProduct.Id).Select(s => new SerialRecord { Id = s.Id, SerialNo = s.SerialNo, Status = s.Status }).ToList()
                : null;

            if (replaceExisting)
            {
                if (targetRoom != null && targetProduct != null)
                {
                    targetRoom.GetSerials(targetProduct.Id).Clear();
                }
                else
                {
                    store.LaptopRooms.Clear();
                }
            }

            var result = new ExcelImportResult();
            var allTouchedRooms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Tek laptop tablosundan yükleniyorsa sadece seri no odaklı oku
            if (targetRoom != null && targetProduct != null)
            {
                var serialSheets = new List<Tuple<List<List<string>>, int, List<string>, int>>();
                foreach (var sheetRows in allSheets)
                {
                    if (sheetRows == null || sheetRows.Count == 0) continue;
                    int limit = Math.Min(sheetRows.Count, 12);
                    for (int r = 0; r < limit; r++)
                    {
                        var normHeader = sheetRows[r].Select(h => NormalizeHeader(CleanCell(h))).ToList();
                        int serialColIdx = FindSerialColumnIndex(normHeader);
                        if (serialColIdx >= 0)
                        {
                            serialSheets.Add(Tuple.Create(sheetRows, r, normHeader, serialColIdx));
                            break;
                        }
                    }
                }

                if (serialSheets.Count > 0)
                {
                    foreach (var tuple in serialSheets)
                        ImportSerialSheet(store, tuple.Item1, tuple.Item2, tuple.Item3, tuple.Item4, result, allTouchedRooms, targetRoom, targetProduct);
                }
                else
                {
                    var sheetRows = allSheets[0];
                    foreach (var row in sheetRows)
                    {
                        if (row == null || row.Count == 0) continue;
                        string sNo = "";
                        string status = "";
                        if (row.Count == 1)
                        {
                            sNo = CleanCell(row[0]);
                        }
                        else
                        {
                            string c0 = CleanCell(row[0]);
                            string c1 = CleanCell(row[1]);
                            string c2 = row.Count > 2 ? CleanCell(row[2]) : "";
                            if (int.TryParse(c0, out _) && !string.IsNullOrWhiteSpace(c1))
                            {
                                sNo = c1;
                                status = c2;
                            }
                            else
                            {
                                sNo = c0;
                                status = c1;
                            }
                        }

                        if (string.IsNullOrWhiteSpace(sNo)) continue;
                        string hCheck = NormalizeHeader(sNo);
                        if (hCheck == "SERI NO" || hCheck == "SERIAL NO" || hCheck == "NO") continue;

                        if (string.IsNullOrWhiteSpace(status)) status = store.Language == "en" ? "Active" : "Aktif";
                        UpsertSerial(targetRoom, targetProduct, sNo, status, result, allTouchedRooms);
                    }
                }
            }
            else
            {
                // Tam Laptop Envanteri import: hem SERİ NO sekmelerini hem Matris / Detay sekmelerini destekle!
                foreach (var sheetRows in allSheets)
                {
                    if (sheetRows == null || sheetRows.Count < 2) continue;

                    int headerRowIdx = FindBestHeaderRow(sheetRows);
                    if (headerRowIdx < 0 || headerRowIdx >= sheetRows.Count - 1) continue;

                    var header = sheetRows[headerRowIdx].Select(h => CleanCell(h)).ToList();
                    var normHeader = header.Select(NormalizeHeader).ToList();
                    if (normHeader.Count(h => !string.IsNullOrEmpty(h)) < 2) continue;

                    int serialColIdx = FindSerialColumnIndex(normHeader);
                    int detailQtyColIdx = FindQuantityColumnIndex(normHeader);
                    int detailProdColIdx = FindProductColumnIndex(normHeader);
                    int detailRoomColIdx = FindRoomColumnIndex(normHeader);

                    if (serialColIdx >= 0)
                    {
                        ImportSerialSheet(store, sheetRows, headerRowIdx, normHeader, serialColIdx, result, allTouchedRooms, null, null);
                    }
                    else if (detailRoomColIdx >= 0 && detailProdColIdx >= 0 && detailQtyColIdx >= 0)
                    {
                        ImportDetailSheet(store, sheetRows, headerRowIdx, normHeader, detailRoomColIdx, detailProdColIdx, detailQtyColIdx, result, allTouchedRooms, true);
                    }
                    else if (IsTransposedProductMatrix(normHeader))
                    {
                        ImportTransposedMatrixSheet(store, sheetRows, headerRowIdx, header, normHeader, result, allTouchedRooms, true);
                    }
                    else
                    {
                        ImportMatrixSheet(store, sheetRows, headerRowIdx, header, normHeader, result, allTouchedRooms, true);
                    }
                }
            }

            result.RoomsImported = allTouchedRooms.Count;

            if (result.RoomsImported == 0 && result.CellEntriesUpdated == 0 && result.SerialsImported == 0 && result.SerialsUpdated == 0)
            {
                if (replaceExisting && backupRooms != null)
                {
                    store.LaptopRooms.Clear();
                    store.LaptopRooms.AddRange(backupRooms);
                }
                if (replaceExisting && backupSerials != null && targetRoom != null && targetProduct != null)
                {
                    var list = targetRoom.GetSerials(targetProduct.Id);
                    list.Clear();
                    list.AddRange(backupSerials);
                }
                throw new Exception("Dosyada içe aktarılacak laptop satırı bulunamadı.\n\nDesteklenen formatlar:\n• Seri No: Room | Laptop | NO | SERİ NO | DURUM\n• Matris: Room | acer laptop | dell laptop ...");
            }

            AppHelper.SyncActivePageRooms(store);
            return result;
        }

        private static void ImportSerialSheet(
            InventoryStore store,
            List<List<string>> rows,
            int headerRowIdx,
            List<string> normHeader,
            int serialColIdx,
            ExcelImportResult result,
            HashSet<string> touchedRooms,
            RoomData defaultRoom = null,
            ProductItem defaultProduct = null)
        {
            int roomColIdx = FindRoomColumnIndex(normHeader);
            int prodColIdx = normHeader.FindIndex(h =>
                h == "LAPTOP" || h == "LAPTOP MODEL" || h == "PC" || h == "BILGISAYAR" ||
                h == "PRODUCT" || h == "URUN" || h == "URUN ADI" ||
                h == "MODEL" || h == "CIHAZ" || h == "DEVICE");
            int statusColIdx = normHeader.FindIndex(h => h == "DURUM" || h == "STATUS");

            for (int r = headerRowIdx + 1; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row == null || serialColIdx >= row.Count) continue;

                string serialNo = CleanCell(row[serialColIdx]);
                if (string.IsNullOrWhiteSpace(serialNo)) continue; // Boş şablon satırlarını atla

                string roomName = (roomColIdx >= 0 && roomColIdx < row.Count ? CleanCell(row[roomColIdx]) : "");
                string prodName = (prodColIdx >= 0 && prodColIdx < row.Count ? CleanCell(row[prodColIdx]) : "");
                string status = (statusColIdx >= 0 && statusColIdx < row.Count ? CleanCell(row[statusColIdx]) : "");

                if (string.IsNullOrWhiteSpace(status)) status = store.Language == "en" ? "Active" : "Aktif";

                RoomData room;
                if (defaultRoom != null && (string.IsNullOrWhiteSpace(roomName) || defaultProduct != null))
                    room = defaultRoom;
                else
                    room = FindOrCreateRoom(store, string.IsNullOrWhiteSpace(roomName) ? (defaultRoom?.Name ?? "inventory") : roomName, true);

                ProductItem prod;
                if (defaultProduct != null && (string.IsNullOrWhiteSpace(prodName) || defaultRoom != null))
                    prod = defaultProduct;
                else
                    prod = FindOrCreateProduct(store, string.IsNullOrWhiteSpace(prodName) ? (defaultProduct?.Name ?? "laptop") : prodName, result, true);

                UpsertSerial(room, prod, serialNo, status, result, touchedRooms);
            }
        }

        private static void UpsertSerial(RoomData room, ProductItem prod, string serialNo, string status, ExcelImportResult result, HashSet<string> touchedRooms)
        {
            if (!room.HasProduct(prod.Id))
            {
                room.SetQuantity(prod.Id, 1);
            }

            var list = room.GetSerials(prod.Id);
            var existingSerial = list.FirstOrDefault(x => x.SerialNo.Equals(serialNo, StringComparison.OrdinalIgnoreCase));
            if (existingSerial != null)
            {
                existingSerial.Status = status;
                result.SerialsUpdated++;
            }
            else
            {
                list.Add(new SerialRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    SerialNo = serialNo,
                    Status = status
                });
                result.SerialsImported++;
            }

            touchedRooms.Add(room.Id);

            if (room.GetQuantity(prod.Id) < list.Count)
            {
                room.SetQuantity(prod.Id, list.Count);
            }
        }

        private static RoomData FindOrCreateRoom(InventoryStore store, string roomName, bool useLaptopBucket)
        {
            var rooms = useLaptopBucket ? store.LaptopRooms : store.Rooms;
            string normalized = NormalizeSpaces(roomName);
            var existing = rooms.FirstOrDefault(r =>
                NormalizeSpaces(r.Name).Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (existing != null) return existing;

            var newRoom = new RoomData
            {
                Id = (useLaptopBucket ? "lr_" : "r_") + Guid.NewGuid().ToString("N").Substring(0, 10),
                Name = normalized,
                Note = ""
            };
            rooms.Add(newRoom);
            return newRoom;
        }

        private static ProductItem FindOrCreateProduct(InventoryStore store, string rawName, ExcelImportResult result, bool useLaptopBucket)
        {
            var products = useLaptopBucket ? store.LaptopProducts : store.Products;
            string clean = NormalizeSpaces(rawName);
            string cleanEn = AppHelper.LocalizeText(clean, true);

            var existing = products.FirstOrDefault(p =>
            {
                string pNorm = NormalizeSpaces(p.Name);
                string pEn = AppHelper.LocalizeText(pNorm, true);
                return pNorm.Equals(clean, StringComparison.OrdinalIgnoreCase) ||
                       pEn.Equals(clean, StringComparison.OrdinalIgnoreCase) ||
                       pEn.Equals(cleanEn, StringComparison.OrdinalIgnoreCase);
            });

            if (existing != null)
            {
                if (!useLaptopBucket && string.IsNullOrWhiteSpace(existing.Category))
                    existing.Category = AppHelper.InferCategory(existing.Name);
                return existing;
            }

            var created = new ProductItem
            {
                Id = (useLaptopBucket ? "lp_" : "p_") + Guid.NewGuid().ToString("N").Substring(0, 10),
                Name = clean,
                Category = useLaptopBucket ? "" : AppHelper.InferCategory(clean),
                PhotoBase64 = null
            };
            products.Add(created);
            result.ProductsAdded++;
            return created;
        }

        private static string CleanCell(string input)
        {
            if (string.IsNullOrEmpty(input)) return "";
            return input.Replace('\u00A0', ' ').Replace("\uFEFF", "").Trim();
        }

        private static string NormalizeSpaces(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            var parts = CleanCell(input).Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", parts);
        }

        private static string NormalizeHeader(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return "";
            string s = NormalizeSpaces(input)
                .Replace('İ', 'I').Replace('ı', 'I').Replace('i', 'I')
                .Replace('Ü', 'U').Replace('ü', 'U')
                .Replace('Ö', 'O').Replace('ö', 'O')
                .Replace('Ş', 'S').Replace('ş', 'S')
                .Replace('Ğ', 'G').Replace('ğ', 'G')
                .Replace('Ç', 'C').Replace('ç', 'C');
            return s.ToUpperInvariant();
        }

        // =====================================================================
        // 3. AKILLI DOSYA TİPİ ALGILA & OKU (.XLSX / .XLSM / .XLS / .CSV)
        // =====================================================================
        private static List<List<List<string>>> ReadAnySpreadsheetSheets(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException("Seçilen Excel dosyası bulunamadı.", filePath);

            byte[] headerBytes = new byte[4];
            int bytesRead = 0;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                bytesRead = fs.Read(headerBytes, 0, 4);
            }

            // 1) ZIP tabanlı OpenXML (.xlsx, .xlsm, .xltx) — sihirli bayt: PK\x03\x04
            bool isZip = bytesRead >= 2 && headerBytes[0] == 0x50 && headerBytes[1] == 0x4B;
            if (isZip)
            {
                return ReadXlsxSheets(filePath);
            }

            // 2) Eski ikili Excel (.xls / OLE2) — sihirli bayt: D0 CF 11 E0
            bool isOle2 = bytesRead >= 4 && headerBytes[0] == 0xD0 && headerBytes[1] == 0xCF && headerBytes[2] == 0x11 && headerBytes[3] == 0xE0;
            if (isOle2)
            {
                string convertedPath = TryConvertLegacyXlsViaExcelCom(filePath);
                if (!string.IsNullOrEmpty(convertedPath) && File.Exists(convertedPath))
                {
                    try
                    {
                        return ReadXlsxSheets(convertedPath);
                    }
                    finally
                    {
                        try { File.Delete(convertedPath); } catch { }
                    }
                }
                throw new Exception("Bu dosya eski Excel 97-2003 (.xls) formatında. Lütfen Excel'de açıp 'Farklı Kaydet → Excel Çalışma Kitabı (.xlsx)' olarak kaydedip tekrar deneyin.");
            }

            // 3) Metin tabanlı CSV / TSV
            var csvRows = ReadCsvRows(filePath);
            var list = new List<List<List<string>>>();
            if (csvRows.Count > 0) list.Add(csvRows);
            return list;
        }

        private static string TryConvertLegacyXlsViaExcelCom(string xlsPath)
        {
            object excelApp = null;
            object workbooks = null;
            object wb = null;
            string tempXlsx = Path.Combine(Path.GetTempPath(), "envanter_conv_" + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                Type excelType = Type.GetTypeFromProgID("Excel.Application");
                if (excelType == null) return null;

                excelApp = Activator.CreateInstance(excelType);
                excelType.InvokeMember("Visible", BindingFlags.SetProperty, null, excelApp, new object[] { false });
                excelType.InvokeMember("DisplayAlerts", BindingFlags.SetProperty, null, excelApp, new object[] { false });

                workbooks = excelType.InvokeMember("Workbooks", BindingFlags.GetProperty, null, excelApp, null);
                wb = workbooks.GetType().InvokeMember("Open", BindingFlags.InvokeMethod, null, workbooks, new object[] { xlsPath, 0, true });
                wb.GetType().InvokeMember("SaveAs", BindingFlags.InvokeMethod, null, wb, new object[] { tempXlsx, 51 }); // 51 = xlOpenXMLWorkbook (.xlsx)
                wb.GetType().InvokeMember("Close", BindingFlags.InvokeMethod, null, wb, new object[] { false });
                return tempXlsx;
            }
            catch
            {
                try { if (File.Exists(tempXlsx)) File.Delete(tempXlsx); } catch { }
                return null;
            }
            finally
            {
                try { if (excelApp != null) excelApp.GetType().InvokeMember("Quit", BindingFlags.InvokeMethod, null, excelApp, null); } catch { }
                try { if (wb != null) Marshal.ReleaseComObject(wb); } catch { }
                try { if (workbooks != null) Marshal.ReleaseComObject(workbooks); } catch { }
                try { if (excelApp != null) Marshal.ReleaseComObject(excelApp); } catch { }
            }
        }

        private static ZipArchiveEntry GetZipEntryIgnoreCase(ZipArchive zip, string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return null;
            string norm = relativePath.Replace('\\', '/').TrimStart('/');
            while (norm.StartsWith("./", StringComparison.Ordinal)) norm = norm.Substring(2);
            if (norm.StartsWith("../", StringComparison.Ordinal)) norm = norm.Substring(3);

            var exact = zip.GetEntry(norm);
            if (exact != null) return exact;

            return zip.Entries.FirstOrDefault(e =>
                string.Equals(e.FullName.Replace('\\', '/').TrimStart('/'), norm, StringComparison.OrdinalIgnoreCase));
        }

        // OpenXML (.xlsx / .xlsm) Okuyucu (Microsoft Excel / Google Sheets / LibreOffice / WPS Tam Uyumlu)
        private static List<List<List<string>>> ReadXlsxSheets(string filePath)
        {
            var sheetsData = new List<List<List<string>>>();

            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                // 1. SharedStrings tablosunu büyük/küçük harf duyarsız oku
                var sharedStrings = new List<string>();
                var ssEntry = GetZipEntryIgnoreCase(zip, "xl/sharedStrings.xml");
                if (ssEntry != null)
                {
                    using (var stream = ssEntry.Open())
                    {
                        var doc = XDocument.Load(stream);
                        XNamespace ns = doc.Root.GetDefaultNamespace();
                        foreach (var si in doc.Root.Elements(ns + "si"))
                        {
                            string fullText = string.Concat(si.Descendants(ns + "t").Select(t => t.Value));
                            sharedStrings.Add(fullText);
                        }
                    }
                }

                // 2. Worksheet yollarını workbook.xml sırasına göre bul
                var sheetPaths = new List<string>();
                var wbEntry = GetZipEntryIgnoreCase(zip, "xl/workbook.xml");
                var relsEntry = GetZipEntryIgnoreCase(zip, "xl/_rels/workbook.xml.rels");

                if (wbEntry != null && relsEntry != null)
                {
                    var ridToTarget = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    using (var rs = relsEntry.Open())
                    {
                        var rdoc = XDocument.Load(rs);
                        XNamespace rns = rdoc.Root.GetDefaultNamespace();
                        foreach (var rel in rdoc.Root.Elements(rns + "Relationship"))
                        {
                            string id = (string)rel.Attribute("Id");
                            string target = (string)rel.Attribute("Target");
                            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                                ridToTarget[id] = target.Replace('\\', '/').TrimStart('/');
                        }
                    }

                    using (var ws = wbEntry.Open())
                    {
                        var wdoc = XDocument.Load(ws);
                        XNamespace wns = wdoc.Root.GetDefaultNamespace();
                        XNamespace rAttrNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                        foreach (var sheetEl in wdoc.Descendants(wns + "sheet"))
                        {
                            string rid = (string)sheetEl.Attribute(rAttrNs + "id");
                            if (!string.IsNullOrEmpty(rid) && ridToTarget.TryGetValue(rid, out string target))
                            {
                                while (target.StartsWith("./", StringComparison.Ordinal)) target = target.Substring(2);
                                while (target.StartsWith("../", StringComparison.Ordinal)) target = target.Substring(3);
                                string fullPath = target.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)
                                    ? target
                                    : "xl/" + target;
                                sheetPaths.Add(fullPath);
                            }
                        }
                    }
                }

                if (sheetPaths.Count == 0)
                {
                    sheetPaths = zip.Entries
                        .Where(e => e.FullName.Replace('\\', '/').StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase)
                                 && e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                        .OrderBy(e => e.FullName)
                        .Select(e => e.FullName)
                        .ToList();
                }

                // 3. Her worksheet'i satır/sütun ızgarasına dönüştür
                foreach (var path in sheetPaths)
                {
                    var entry = GetZipEntryIgnoreCase(zip, path);
                    if (entry == null) continue;

                    var grid = new List<List<string>>();
                    using (var stream = entry.Open())
                    {
                        var doc = XDocument.Load(stream);
                        XNamespace ns = doc.Root.GetDefaultNamespace();

                        foreach (var rowEl in doc.Descendants(ns + "row"))
                        {
                            var rowCells = new List<string>();
                            int fallbackCol = 0;

                            foreach (var cEl in rowEl.Elements(ns + "c"))
                            {
                                string cellRef = (string)cEl.Attribute("r");
                                int colIdx = !string.IsNullOrEmpty(cellRef) ? CellRefToColIndex(cellRef) : fallbackCol;
                                fallbackCol = colIdx + 1;

                                while (rowCells.Count <= colIdx)
                                    rowCells.Add("");

                                string cellType = ((string)cEl.Attribute("t") ?? "").Trim();
                                string cellValue = "";

                                if (cellType == "s")
                                {
                                    string v = cEl.Element(ns + "v")?.Value;
                                    if (int.TryParse(v, out int ssIdx) && ssIdx >= 0 && ssIdx < sharedStrings.Count)
                                        cellValue = sharedStrings[ssIdx];
                                }
                                else if (cellType == "inlineStr")
                                {
                                    cellValue = string.Concat(cEl.Descendants(ns + "t").Select(t => t.Value));
                                }
                                else if (cellType == "e")
                                {
                                    cellValue = ""; // #DIV/0!, #VALUE! vb. Excel formül hatalarını yoksay
                                }
                                else
                                {
                                    cellValue = cEl.Element(ns + "v")?.Value ?? "";
                                }

                                rowCells[colIdx] = cellValue;
                            }

                            if (rowCells.Any(x => !string.IsNullOrWhiteSpace(x)))
                                grid.Add(rowCells);
                        }
                    }

                    if (grid.Count > 0)
                        sheetsData.Add(grid);
                }
            }

            return sheetsData;
        }

        // CSV Okuyucu (Excel'de açık dosya desteği + UTF-8 / Türkçe Windows-1254 otomatik algılama)
        private static List<List<string>> ReadCsvRows(string filePath)
        {
            byte[] rawBytes;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                rawBytes = ms.ToArray();
            }

            string content = DecodeTextSmart(rawBytes);
            var result = new List<List<string>>();
            var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return result;

            // Excel'in bazen eklediği "sep=;" satırını otomatik tanı ve atla
            int startLine = 0;
            char sep = ';';
            string firstTrim = lines[0].Trim();
            if (firstTrim.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && firstTrim.Length >= 5)
            {
                sep = firstTrim[4];
                startLine = 1;
            }
            else
            {
                string probe = lines[0];
                int semi = probe.Count(c => c == ';');
                int comma = probe.Count(c => c == ',');
                int tab = probe.Count(c => c == '\t');
                if (tab > semi && tab > comma) sep = '\t';
                else if (comma > semi) sep = ',';
                else sep = ';';
            }

            for (int i = startLine; i < lines.Length; i++)
            {
                result.Add(ParseCsvLine(lines[i], sep));
            }
            return result;
        }

        private static string DecodeTextSmart(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return "";
            // UTF-8 BOM varsa direkt UTF-8
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            // UTF-16 LE BOM
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);

            try
            {
                // Katı UTF-8 kontrolü: geçersiz Türkçe ANSI baytları varsa hata atar -> Windows-1254'e düşer
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch
            {
                try { return Encoding.GetEncoding(1254).GetString(bytes); }
                catch { return Encoding.Default.GetString(bytes); }
            }
        }

        private static List<string> ParseCsvLine(string line, char sep)
        {
            var cells = new List<string>();
            var sb = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (ch == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = !inQuotes;
                    }
                }
                else if (ch == sep && !inQuotes)
                {
                    cells.Add(CleanCell(sb.ToString()));
                    sb.Clear();
                }
                else
                {
                    sb.Append(ch);
                }
            }
            cells.Add(CleanCell(sb.ToString()));
            return cells;
        }
    }
}
