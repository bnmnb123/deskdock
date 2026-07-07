using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace deskdock.Helpers
{
    /// <summary>
    /// Persists per-item tags to %LocalAppData%\DeskDock\tags.xml.
    /// Format: &lt;Tags&gt;&lt;Item id="GUID" name="Chrome" tags="browser,work" /&gt; ... &lt;/Tags&gt;
    /// </summary>
    public class TagStore
    {
        private readonly string _filePath;

        // in-memory cache: ItemId → comma-separated tags string
        private readonly Dictionary<Guid, string> _data = new();

        public TagStore(string appDataPath)
        {
            _filePath = Path.Combine(appDataPath, "tags.xml");
            Load();
        }

        // ─── Public API ──────────────────────────────────────────────────────

        /// <summary>Returns the raw comma-separated tags string for an item (empty if none).</summary>
        public string GetTags(Guid id)
        {
            return _data.TryGetValue(id, out var t) ? t : string.Empty;
        }

        /// <summary>
        /// Sets tags for an item and immediately persists the XML file.
        /// Pass an empty string to remove all tags.
        /// </summary>
        public void SetTags(Guid id, string itemName, string tags)
        {
            tags = tags?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(tags))
                _data.Remove(id);
            else
                _data[id] = tags;

            Save(id, itemName, tags);
        }

        /// <summary>
        /// Returns true if any of the item's tags contain the query (case-insensitive).
        /// </summary>
        public bool TagsMatch(Guid id, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return false;
            string tags = GetTags(id);
            if (string.IsNullOrEmpty(tags)) return false;

            foreach (var tag in tags.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (tag.Trim().Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        // ─── Persistence ─────────────────────────────────────────────────────

        private void Load()
        {
            _data.Clear();
            if (!File.Exists(_filePath)) return;

            try
            {
                var doc = XDocument.Load(_filePath);
                foreach (var el in doc.Root?.Elements("Item") ?? [])
                {
                    string? idStr = (string?)el.Attribute("id");
                    string? tags  = (string?)el.Attribute("tags");
                    if (Guid.TryParse(idStr, out var id) && !string.IsNullOrWhiteSpace(tags))
                        _data[id] = tags;
                }
            }
            catch { /* corrupt file — start fresh */ }
        }

        private void Save(Guid changedId, string changedName, string changedTags)
        {
            try
            {
                // Rebuild XML from current in-memory dict
                XDocument doc;
                if (File.Exists(_filePath))
                {
                    try { doc = XDocument.Load(_filePath); }
                    catch { doc = new XDocument(new XElement("Tags")); }
                }
                else
                {
                    doc = new XDocument(new XElement("Tags"));
                }

                var root = doc.Root ?? new XElement("Tags");

                // Find existing element for this id, or create new
                XElement? existing = null;
                foreach (var el in root.Elements("Item"))
                {
                    if (Guid.TryParse((string?)el.Attribute("id"), out var eid) && eid == changedId)
                    {
                        existing = el;
                        break;
                    }
                }

                if (string.IsNullOrEmpty(changedTags))
                {
                    // Remove entry
                    existing?.Remove();
                }
                else
                {
                    if (existing == null)
                    {
                        existing = new XElement("Item");
                        root.Add(existing);
                    }
                    existing.SetAttributeValue("id", changedId.ToString());
                    existing.SetAttributeValue("name", changedName);
                    existing.SetAttributeValue("tags", changedTags);
                }

                doc.Save(_filePath);
            }
            catch { /* silently ignore write errors */ }
        }
    }
}
