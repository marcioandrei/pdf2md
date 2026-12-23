using Microsoft.Data.Sqlite;
using PDF2MD.Core.Conversion;
using PDF2MD.Core.Models;

namespace PDF2MD.Core.Integrations;

public sealed class ZoteroCollectionNode
{
    public long LibraryId { get; init; }
    public long? CollectionId { get; init; } // null = entire library
    public long? ParentCollectionId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string LibraryName { get; init; } = string.Empty;
    public bool IsGroupLibrary { get; init; }
    public List<ZoteroCollectionNode> Children { get; } = new();
}

public sealed class ZoteroPdfEntry
{
    public string PdfPath { get; init; } = string.Empty;
    public bool ExistsOnDisk { get; init; }
    public DocumentMetadata Metadata { get; init; } = new();
}

public static class ZoteroService
{
    public static string? FindZoteroDataDirectory()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaultDir = Path.Combine(userProfile, "Zotero");
        if (File.Exists(Path.Combine(defaultDir, "zotero.sqlite")))
            return defaultDir;
        return null;
    }

    public static bool IsInsideZoteroStorage(string pdfPath)
    {
        var norm = Path.GetFullPath(pdfPath);
        return norm.Contains(@"\Zotero\storage\", StringComparison.OrdinalIgnoreCase) ||
               norm.Contains(@"/Zotero/storage/", StringComparison.OrdinalIgnoreCase);
    }

    public static string CreateSafeReadOnlyCopy(string zoteroDataDir)
    {
        var src = Path.Combine(zoteroDataDir, "zotero.sqlite");
        var tempDir = Path.Combine(Path.GetTempPath(), "PDF2MD");
        Directory.CreateDirectory(tempDir);
        var dest = Path.Combine(tempDir, $"zotero-copy-{Guid.NewGuid():N}.sqlite");
        File.Copy(src, dest, overwrite: true);
        return dest;
    }

    public static List<ZoteroCollectionNode> LoadLibrariesAndCollections(string zoteroDataDir)
    {
        var copyPath = CreateSafeReadOnlyCopy(zoteroDataDir);
        try
        {
            using var conn = new SqliteConnection($"Data Source={copyPath};Mode=ReadOnly;");
            conn.Open();

            var libraries = new Dictionary<long, ZoteroCollectionNode>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT l.libraryID, l.type, COALESCE(g.name, 'Minha Biblioteca')
                    FROM libraries l
                    LEFT JOIN groups g ON g.libraryID = l.libraryID
                    ORDER BY l.libraryID";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var libId = r.GetInt64(0);
                    var type = r.GetString(1);
                    var name = r.GetString(2);
                    libraries[libId] = new ZoteroCollectionNode
                    {
                        LibraryId = libId,
                        CollectionId = null,
                        Name = name,
                        LibraryName = name,
                        IsGroupLibrary = !type.Equals("user", StringComparison.OrdinalIgnoreCase)
                    };
                }
            }

            var allCols = new Dictionary<long, ZoteroCollectionNode>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
                    SELECT collectionID, collectionName, parentCollectionID, libraryID
                    FROM collections
                    ORDER BY collectionName COLLATE NOCASE";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var cid = r.GetInt64(0);
                    var name = r.GetString(1);
                    long? parentId = r.IsDBNull(2) ? null : r.GetInt64(2);
                    var libId = r.GetInt64(3);
                    var libName = libraries.TryGetValue(libId, out var lib) ? lib.LibraryName : "Biblioteca";
                    allCols[cid] = new ZoteroCollectionNode
                    {
                        LibraryId = libId,
                        CollectionId = cid,
                        ParentCollectionId = parentId,
                        Name = name,
                        LibraryName = libName,
                        IsGroupLibrary = libraries.TryGetValue(libId, out var l2) && l2.IsGroupLibrary
                    };
                }
            }

            foreach (var node in allCols.Values)
            {
                if (node.ParentCollectionId.HasValue && allCols.TryGetValue(node.ParentCollectionId.Value, out var parent))
                    parent.Children.Add(node);
                else if (libraries.TryGetValue(node.LibraryId, out var libRoot))
                    libRoot.Children.Add(node);
            }

            return libraries.Values.ToList();
        }
        finally
        {
            try { File.Delete(copyPath); } catch { }
        }
    }

    public static List<ZoteroPdfEntry> LoadPdfsForNode(string zoteroDataDir, ZoteroCollectionNode node, bool includeSubcollections)
    {
        var copyPath = CreateSafeReadOnlyCopy(zoteroDataDir);
        try
        {
            using var conn = new SqliteConnection($"Data Source={copyPath};Mode=ReadOnly;");
            conn.Open();

            HashSet<long>? targetCollections = null;
            if (node.CollectionId.HasValue)
            {
                targetCollections = new HashSet<long> { node.CollectionId.Value };
                if (includeSubcollections)
                    CollectDescendantIds(node, targetCollections);
            }

            // Find parent item IDs
            var itemIds = new HashSet<long>();
            using (var cmd = conn.CreateCommand())
            {
                if (targetCollections == null)
                {
                    cmd.CommandText = @"
                        SELECT itemID FROM items
                        WHERE libraryID = @lib AND itemID NOT IN (SELECT itemID FROM deletedItems)";
                    cmd.Parameters.AddWithValue("@lib", node.LibraryId);
                }
                else
                {
                    var idList = string.Join(",", targetCollections);
                    cmd.CommandText = $@"
                        SELECT DISTINCT ci.itemID
                        FROM collectionItems ci
                        JOIN items i ON i.itemID = ci.itemID
                        WHERE ci.collectionID IN ({idList})
                          AND i.itemID NOT IN (SELECT itemID FROM deletedItems)";
                }

                using var r = cmd.ExecuteReader();
                while (r.Read()) itemIds.Add(r.GetInt64(0));
            }

            if (itemIds.Count == 0) return new List<ZoteroPdfEntry>();

            var storageDir = Path.Combine(zoteroDataDir, "storage");
            var entries = new List<ZoteroPdfEntry>();

            // Query PDF attachments whose parentItemID is in itemIds (or standalone attachments in itemIds)
            var idsCsv = string.Join(",", itemIds);
            var attachments = new List<(long AttItemId, long ParentItemId, string AttKey, string ParentKey, string PathVal, string ItemType)>();

            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = $@"
                    SELECT ia.itemID, COALESCE(ia.parentItemID, ia.itemID), attItem.key, parentItem.key, ia.path, it.typeName
                    FROM itemAttachments ia
                    JOIN items attItem ON attItem.itemID = ia.itemID
                    JOIN items parentItem ON parentItem.itemID = COALESCE(ia.parentItemID, ia.itemID)
                    JOIN itemTypes it ON it.itemTypeID = parentItem.itemTypeID
                    WHERE ia.contentType = 'application/pdf'
                      AND attItem.itemID NOT IN (SELECT itemID FROM deletedItems)
                      AND (ia.parentItemID IN ({idsCsv}) OR ia.itemID IN ({idsCsv}))";

                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    attachments.Add((
                        r.GetInt64(0),
                        r.GetInt64(1),
                        r.GetString(2),
                        r.GetString(3),
                        r.IsDBNull(4) ? "" : r.GetString(4),
                        r.GetString(5)));
                }
            }

            foreach (var att in attachments)
            {
                var pdfPath = ResolveAttachmentPath(storageDir, att.AttKey, att.PathVal);
                if (string.IsNullOrWhiteSpace(pdfPath)) continue;

                var meta = LoadItemMetadata(conn, att.ParentItemId, att.AttItemId, att.ParentKey, att.ItemType, node.IsGroupLibrary, node.LibraryId);
                entries.Add(new ZoteroPdfEntry
                {
                    PdfPath = pdfPath,
                    ExistsOnDisk = File.Exists(pdfPath),
                    Metadata = meta
                });
            }

            return entries;
        }
        finally
        {
            try { File.Delete(copyPath); } catch { }
        }
    }

    private static string ResolveAttachmentPath(string storageDir, string attKey, string pathVal)
    {
        if (string.IsNullOrWhiteSpace(pathVal)) return string.Empty;
        if (pathVal.StartsWith("storage:", StringComparison.OrdinalIgnoreCase))
        {
            var rel = pathVal["storage:".Length..];
            return Path.Combine(storageDir, attKey, rel);
        }
        if (Path.IsPathRooted(pathVal))
            return pathVal;
        return Path.Combine(storageDir, attKey, pathVal);
    }

    private static DocumentMetadata LoadItemMetadata(
        SqliteConnection conn,
        long parentItemId,
        long attachmentItemId,
        string parentKey,
        string itemType,
        bool isGroup,
        long libraryId)
    {
        var meta = new DocumentMetadata
        {
            FromZotero = true,
            ItemType = itemType,
            ZoteroUri = isGroup
                ? $"zotero://select/groups/{libraryId}/items/{parentKey}"
                : $"zotero://select/library/items/{parentKey}"
        };

        // Fields
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
                SELECT f.fieldName, v.value
                FROM itemData id
                JOIN fields f ON f.fieldID = id.fieldID
                JOIN itemDataValues v ON v.valueID = id.valueID
                WHERE id.itemID = @id";
            cmd.Parameters.AddWithValue("@id", parentItemId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var field = r.GetString(0);
                var val = r.GetString(1).Trim();
                switch (field)
                {
                    case "title": meta.Title = val; break;
                    case "publicationTitle": meta.Journal = val; break;
                    case "volume": meta.Volume = val; break;
                    case "issue": meta.Issue = val; break;
                    case "pages": meta.PageRange = val; break;
                    case "DOI":
                        meta.Doi = val;
                        meta.Url ??= $"https://doi.org/{val}";
                        break;
                    case "url":
                        if (string.IsNullOrWhiteSpace(meta.Url)) meta.Url = val;
                        break;
                    case "date":
                        var m = System.Text.RegularExpressions.Regex.Match(val, @"\b(19\d{2}|20\d{2})\b");
                        if (m.Success && int.TryParse(m.Groups[1].Value, out var yr)) meta.Year = yr;
                        break;
                    case "extra":
                        var ck = System.Text.RegularExpressions.Regex.Match(val, @"Citation Key:\s*(\S+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                        if (ck.Success) meta.CiteKey = ck.Groups[1].Value.Trim();
                        break;
                }
            }
        }

        // Creators (deduplicated)
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
                SELECT c.firstName, c.lastName
                FROM itemCreators ic
                JOIN creators c ON c.creatorID = ic.creatorID
                WHERE ic.itemID = @id
                ORDER BY ic.orderIndex";
            cmd.Parameters.AddWithValue("@id", parentItemId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var fn = r.IsDBNull(0) ? "" : r.GetString(0).Trim();
                var ln = r.IsDBNull(1) ? "" : r.GetString(1).Trim();
                var full = string.IsNullOrWhiteSpace(fn) ? ln : $"{fn} {ln}";
                if (!string.IsNullOrWhiteSpace(full) && !meta.Authors.Contains(full, StringComparer.OrdinalIgnoreCase))
                    meta.Authors.Add(full);
            }
        }

        // Generate fallback citekey if Better BibTeX wasn't in Extra
        if (string.IsNullOrWhiteSpace(meta.CiteKey) && meta.Authors.Count > 0)
        {
            var firstAuthorLast = meta.Authors[0].Split(' ').LastOrDefault() ?? "autor";
            var cleanLast = System.Text.RegularExpressions.Regex.Replace(firstAuthorLast, @"[^\p{L}\p{N}]", "");
            meta.CiteKey = $"{cleanLast}{(meta.Year.HasValue ? meta.Year.Value.ToString() : "")}";
        }

        // Tags
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = @"
                SELECT t.name
                FROM itemTags it
                JOIN tags t ON t.tagID = it.tagID
                WHERE it.itemID = @id";
            cmd.Parameters.AddWithValue("@id", parentItemId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var tag = r.GetString(0).Trim();
                if (!string.IsNullOrWhiteSpace(tag) && !meta.Keywords.Contains(tag, StringComparer.OrdinalIgnoreCase))
                    meta.Keywords.Add(tag);
            }
        }

        // Zotero 6/7 PDF Annotations (itemAnnotations table)
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT type, text, comment, color, pageLabel, sortIndex
                FROM itemAnnotations
                WHERE parentItemID = @attId
                ORDER BY sortIndex";
            cmd.Parameters.AddWithValue("@attId", attachmentItemId);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                int typeCode = r.IsDBNull(0) ? 1 : r.GetInt32(0);
                var quoted = r.IsDBNull(1) ? null : r.GetString(1).Trim();
                var comment = r.IsDBNull(2) ? null : r.GetString(2).Trim();
                var color = r.IsDBNull(3) ? null : r.GetString(3).Trim();
                var pageLabel = r.IsDBNull(4) ? null : r.GetString(4).Trim();
                var sortIndex = r.IsDBNull(5) ? "00001" : r.GetString(5);

                int pageNum = 1;
                var firstPart = sortIndex.Split('|').FirstOrDefault();
                if (int.TryParse(firstPart, out var pn)) pageNum = pn + 1;

                if (string.IsNullOrWhiteSpace(quoted) && string.IsNullOrWhiteSpace(comment))
                    continue;

                meta.ZoteroAnnotations.Add(new DocumentAnnotation
                {
                    PageNumber = pageNum,
                    PageLabel = pageLabel,
                    Kind = typeCode == 2 ? "Note" : typeCode == 4 ? "Underline" : "Highlight",
                    QuotedText = quoted,
                    Comment = comment,
                    Color = color,
                    Source = "Zotero"
                });
            }
        }
        catch
        {
            // Older Zotero DB without itemAnnotations table
        }

        return meta;
    }

    public static string BuildCustomFileName(string originalPdfPath, DocumentMetadata? meta, ZoteroNamingPattern pattern)
    {
        var origBase = Path.GetFileNameWithoutExtension(originalPdfPath);
        if (meta == null || !meta.FromZotero || pattern == ZoteroNamingPattern.OriginalFileName)
            return origBase;

        if (pattern == ZoteroNamingPattern.CiteKey && !string.IsNullOrWhiteSpace(meta.CiteKey))
            return GraphicsExtractor.SanitizeFileName(meta.CiteKey);

        if (pattern == ZoteroNamingPattern.AuthorYearTitle)
        {
            var author = meta.Authors.FirstOrDefault()?.Split(' ').LastOrDefault() ?? "Autor";
            var year = meta.Year.HasValue ? $" ({meta.Year.Value})" : "";
            var title = !string.IsNullOrWhiteSpace(meta.Title) ? meta.Title : origBase;
            if (title.Length > 70) title = title[..70].Trim();
            return GraphicsExtractor.SanitizeFileName($"{author}{year} - {title}");
        }

        return origBase;
    }

    private static void CollectDescendantIds(ZoteroCollectionNode node, HashSet<long> ids)
    {
        foreach (var child in node.Children)
        {
            if (child.CollectionId.HasValue)
                ids.Add(child.CollectionId.Value);
            CollectDescendantIds(child, ids);
        }
    }
}
