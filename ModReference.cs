using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ModHearth
{
    /// <summary>
    /// Stores all data relevant to a mod.
    /// More comprehensive than DFHMod, but not used in the actual creation of modpacks.
    /// </summary>
    public class ModReference
    {
        // Data found in modinfo files.
        public string ID;
        public string numericVersion;
        public string displayedVersion;
        public string earliestCompatibleNumericVersion;
        public string earliestCompatibleDisplayedVersion;
        public string author;
        public string name;
        public string description;

        public string steamName;
        public string steamDescription;
        public string steamID;

        public List<string> require_before_me;
        public List<string> require_after_me;
        public List<string> conflicts_with;

        // Path of mod folder, not path to info.
        public string path;

        // True when optional info.txt metadata could not be read.
        public bool MissingInfoFile = false;

        public bool InfoFileFound => !MissingInfoFile;
        public string InfoFilePath { get; private set; } = "";
        public string SourcePath => path;
        public string SourceDirectory => path;
        public string RawInfoText { get; private set; } = "";
        public string ModId => ID;
        public string DisplayName => name;
        public string Name => name;
        public string DisplayedVersion => displayedVersion;
        public string NumericVersion => numericVersion;
        public string Author => author;
        public string Description => description;
        public List<string> Tags { get; private set; } = new List<string>();
        public string MetadataWarning { get; private set; } = "";
        public string MissingInfoWarning => MetadataWarning;
        public bool MetadataLoadedFromDfHackMemory { get; private set; }
        public List<string> MustBeAfter => require_before_me;
        public List<string> MustBeBefore => require_after_me;
        public List<string> Conflicts => conflicts_with;

        // Is this modref missing a version (one mod did this, dfhack set version to 1 so this matches it).
        public bool MissingVersion = false;

        // Does this mod have mods it needs loaded before it, mods it needs loaded after it, or conflicts.
        public bool problematic;

        // #FIXME: pointless constructor.
        public ModReference(string ID, string numericVersion, string displayedVersion, string earliestCompatibleNumericVersion, string earliestCompatibleDisplayedVersion, string author, string name, string description, string steamName, string steamDescription, string steamID, string path)
        {
            this.ID = ID;
            this.numericVersion = numericVersion;
            this.displayedVersion = displayedVersion;
            this.earliestCompatibleNumericVersion = earliestCompatibleNumericVersion;
            this.earliestCompatibleDisplayedVersion = earliestCompatibleDisplayedVersion;
            this.author = author;
            this.name = name;
            this.description = description;
            this.steamName = steamName;
            this.steamDescription = steamDescription;
            this.steamID = steamID;
            this.path = path;
            problematic = false;
            InfoFilePath = "";
            RawInfoText = "";
            Tags = new List<string>();
            MetadataWarning = "";
            MetadataLoadedFromDfHackMemory = false;

            require_before_me = new List<string>();
            require_after_me = new List<string>();
            conflicts_with = new List<string>();
        }

        public ModReference(Dictionary<string, string> modMemoryData)
        {
            Dictionary<string, string> mmd = modMemoryData;
            ID = GetFirstModValue(mmd, "(unknown)", "id", "header_id");
            numericVersion = GetFirstModValue(mmd, "1", "numeric_version");
            displayedVersion = GetFirstModValue(mmd, numericVersion, "displayed_version");
            earliestCompatibleNumericVersion = GetFirstModValue(mmd, numericVersion, "earliest_compatible_numeric_version", "earliest_compat_numeric_version");
            earliestCompatibleDisplayedVersion = GetFirstModValue(mmd, FormatNumericVersionForDisplay(earliestCompatibleNumericVersion), "earliest_compatible_displayed_version");
            author = GetFirstModValue(mmd, "", "author");
            name = GetFirstModValue(mmd, ID, "name", "displayed_name", "header_name");
            description = GetFirstModValue(mmd, "", "description");
            path = NormalizePath(GetFirstModValue(mmd, "", "src_dir", "source_dir"));
            steamID = GetModValue(mmd, "steam_file_id", "0"); // FIXME: dubious
            steamName = GetModValue(mmd, "steam_title", "");
            steamDescription = GetModValue(mmd, "steam_description", "");
            Tags = SplitMetadataList(GetFirstModValue(mmd, "", "steam_tags", "steam_tag")).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            require_before_me = SplitMetadataList(GetFirstModValue(mmd, "", "must_be_after", "requires_id_before_me"));
            require_after_me = SplitMetadataList(GetFirstModValue(mmd, "", "must_be_before", "requires_id_after_me"));
            conflicts_with = SplitMetadataList(GetFirstModValue(mmd, "", "conflicts", "conflicts_with_id"));
            ApplyRawDependencyFallbacks(GetModValue(mmd, "dependencies", ""));
            MetadataLoadedFromDfHackMemory = HasDfHackDetailMetadata(mmd);

            // Current DF/Steam layouts do not always expose info.txt at the old installed_mods path.
            // Treat it as optional metadata so a missing local file does not prevent the mod from loading.
            string modInfo = TryReadModInfo(mmd, out string foundInfoPath);
            MissingInfoFile = string.IsNullOrEmpty(foundInfoPath);
            InfoFilePath = foundInfoPath;
            RawInfoText = modInfo;

            if (!MissingInfoFile)
            {
                ApplyInfoTokenFallbacks(ParseInfoTokens(modInfo));
            }
            else
            {
                MetadataWarning = MetadataLoadedFromDfHackMemory
                    ? "Local info.txt not found; metadata loaded from DFHack memory."
                    : $"Warning: info.txt not found for {name} ({ID}).";
            }

            // Set problematic based on if this mod has extra needs.
            problematic = require_before_me.Count != 0 || require_after_me.Count != 0 || conflicts_with.Count != 0;

        }

        private void ApplyInfoTokenFallbacks(Dictionary<string, List<string>> infoTokens)
        {
            ID = FirstInfoTokenIfMissing(infoTokens, "ID", ID, "(unknown)");
            numericVersion = FirstInfoTokenIfMissing(infoTokens, "NUMERIC_VERSION", numericVersion, "1");
            displayedVersion = FirstInfoTokenIfMissing(infoTokens, "DISPLAYED_VERSION", displayedVersion, numericVersion);
            earliestCompatibleNumericVersion = FirstInfoTokenIfMissing(infoTokens, "EARLIEST_COMPATIBLE_NUMERIC_VERSION", earliestCompatibleNumericVersion, numericVersion);
            earliestCompatibleDisplayedVersion = FirstInfoTokenIfMissing(infoTokens, "EARLIEST_COMPATIBLE_DISPLAYED_VERSION", earliestCompatibleDisplayedVersion, FormatNumericVersionForDisplay(earliestCompatibleNumericVersion));
            author = FirstInfoTokenIfMissing(infoTokens, "AUTHOR", author, "");
            name = FirstInfoTokenIfMissing(infoTokens, "NAME", name, ID);
            description = FirstInfoTokenIfMissing(infoTokens, "DESCRIPTION", description, "");

            if (Tags.Count == 0 && infoTokens.TryGetValue("STEAM_TAG", out List<string>? tags))
            {
                Tags = tags.Where(tag => !string.IsNullOrWhiteSpace(tag)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            }

            if (require_before_me.Count == 0)
                require_before_me = GetInfoTokenList(infoTokens, "REQUIRES_ID_BEFORE_ME");
            if (require_after_me.Count == 0)
                require_after_me = GetInfoTokenList(infoTokens, "REQUIRES_ID_AFTER_ME");
            if (conflicts_with.Count == 0)
                conflicts_with = GetInfoTokenList(infoTokens, "CONFLICTS_WITH_ID");
        }

        private static string FirstInfoTokenIfMissing(Dictionary<string, List<string>> infoTokens, string key, string current, string missingFallback)
        {
            if (!IsMissingMetadata(current, missingFallback))
            {
                return current;
            }

            return FirstInfoToken(infoTokens, key, current);
        }

        private static string FirstInfoToken(Dictionary<string, List<string>> infoTokens, string key, string fallback)
        {
            if (infoTokens.TryGetValue(key, out List<string>? values))
            {
                string? value = values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            return fallback;
        }

        private static List<string> GetInfoTokenList(Dictionary<string, List<string>> infoTokens, string key)
        {
            if (!infoTokens.TryGetValue(key, out List<string>? values))
            {
                return new List<string>();
            }

            return values.Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static Dictionary<string, List<string>> ParseInfoTokens(string modInfo)
        {
            Dictionary<string, List<string>> infoTokens = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(modInfo))
            {
                return infoTokens;
            }

            MatchCollection tokenMatches = Regex.Matches(modInfo, @"\[(?<token>[A-Z0-9_]+):(?<value>[^\]]*)\]", RegexOptions.IgnoreCase);
            foreach (Match match in tokenMatches)
            {
                if (!match.Success)
                {
                    continue;
                }

                string token = match.Groups["token"].Value.Trim().ToUpperInvariant();
                string value = match.Groups["value"].Value.Trim();
                if (string.IsNullOrEmpty(token))
                {
                    continue;
                }

                if (!infoTokens.TryGetValue(token, out List<string>? values))
                {
                    values = new List<string>();
                    infoTokens[token] = values;
                }

                values.Add(value);
            }

            return infoTokens;
        }

        private static string GetModValue(Dictionary<string, string> data, string key, string fallback)
        {
            if (data.TryGetValue(key, out string? value) && value != null)
            {
                return value;
            }

            return fallback;
        }

        private static string GetFirstModValue(Dictionary<string, string> data, string fallback, params string[] keys)
        {
            foreach (string key in keys)
            {
                if (data.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value))
                {
                    return value;
                }
            }

            return fallback;
        }

        private static bool HasDfHackDetailMetadata(Dictionary<string, string> data)
        {
            return new[]
            {
                "author",
                "description",
                "steam_tags",
                "must_be_after",
                "must_be_before",
                "conflicts",
                "dependencies",
            }.Any(key => data.TryGetValue(key, out string? value) && !string.IsNullOrWhiteSpace(value));
        }

        private static bool IsMissingMetadata(string value, string missingFallback)
        {
            return string.IsNullOrWhiteSpace(value)
                || value == "(unknown)"
                || (!string.IsNullOrWhiteSpace(missingFallback) && value == missingFallback);
        }

        private static List<string> SplitMetadataList(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return new List<string>();
            }

            return value
                .Split(new[] { '\n', '\r', '|', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Trim())
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void ApplyRawDependencyFallbacks(string rawDependencies)
        {
            if (string.IsNullOrWhiteSpace(rawDependencies))
            {
                return;
            }

            foreach (string rawDependency in SplitMetadataList(rawDependencies))
            {
                int separatorIndex = rawDependency.LastIndexOf(':');
                if (separatorIndex <= 0 || separatorIndex == rawDependency.Length - 1)
                {
                    continue;
                }

                string kind = rawDependency.Substring(0, separatorIndex).Trim().ToLowerInvariant();
                string dependency = rawDependency.Substring(separatorIndex + 1).Trim();
                if (string.IsNullOrWhiteSpace(dependency))
                {
                    continue;
                }

                if (kind.Contains("before") && !require_before_me.Contains(dependency, StringComparer.OrdinalIgnoreCase))
                {
                    require_before_me.Add(dependency);
                }
                else if (kind.Contains("after") && !require_after_me.Contains(dependency, StringComparer.OrdinalIgnoreCase))
                {
                    require_after_me.Add(dependency);
                }
                else if (!require_before_me.Contains(dependency, StringComparer.OrdinalIgnoreCase)
                    && !require_after_me.Contains(dependency, StringComparer.OrdinalIgnoreCase))
                {
                    // DFHack can expose dependency kinds as opaque values; default to the
                    // in-game "Must be after" interpretation rather than hiding the hint.
                    require_before_me.Add(dependency);
                }
            }
        }

        private static string FormatNumericVersionForDisplay(string numericVersion)
        {
            if (string.IsNullOrWhiteSpace(numericVersion) || numericVersion.Contains('.'))
            {
                return numericVersion;
            }

            string trimmed = numericVersion.Trim();
            if (trimmed.Length <= 2)
            {
                return trimmed;
            }

            return trimmed.Substring(0, trimmed.Length - 2) + "." + trimmed.Substring(trimmed.Length - 2);
        }

        private static string NormalizePath(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "" : value.Replace('/', Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static string TryReadModInfo(Dictionary<string, string> data, out string foundInfoPath)
        {
            foundInfoPath = "";
            List<string> candidates = BuildInfoPathCandidates(data);

            foreach (string candidate in candidates)
            {
                try
                {
                    if (!File.Exists(candidate))
                    {
                        continue;
                    }

                    foundInfoPath = candidate;
                    return File.ReadAllText(candidate);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DirectoryNotFoundException)
                {
                    Console.WriteLine($"Warning: unable to read info.txt at {candidate}: {ex.Message}");
                }
            }

            string modName = GetModValue(data, "name", "(unknown name)");
            string modId = GetModValue(data, "id", "(unknown id)");
            string srcDir = GetModValue(data, "src_dir", "(unknown src_dir)");
            Console.WriteLine($"Warning: info.txt not found for {modName} ({modId}) at {srcDir}.");
            Console.WriteLine("Checked candidate paths:");
            foreach (string candidate in candidates)
            {
                Console.WriteLine("   " + candidate);
            }

            return "";
        }

        private static List<string> BuildInfoPathCandidates(Dictionary<string, string> data)
        {
            List<string> candidates = new List<string>();
            string srcDir = NormalizePath(GetModValue(data, "src_dir", ""));
            string absolutePath = NormalizePath(GetModValue(data, "absolute_path", ""));
            string dfRoot = FindDwarfFortressRoot(srcDir);
            if (string.IsNullOrEmpty(dfRoot))
            {
                dfRoot = FindDwarfFortressRoot(absolutePath);
            }

            AddInfoCandidate(candidates, srcDir);
            AddInfoCandidate(candidates, absolutePath);
            AddInfoCandidate(candidates, RemoveTrailingNumericSuffix(srcDir));
            AddInfoCandidate(candidates, RemoveTrailingNumericSuffix(absolutePath));

            string folderName = GetLastPathPart(srcDir);
            if (string.IsNullOrEmpty(folderName))
            {
                folderName = GetLastPathPart(absolutePath);
            }

            string normalizedFolderName = RemoveTrailingNumericSuffix(folderName);
            if (!string.IsNullOrEmpty(dfRoot))
            {
                foreach (string root in new[]
                {
                    Path.Combine(dfRoot, "data", "installed_mods"),
                    Path.Combine(dfRoot, "mods"),
                    Path.Combine(dfRoot, "Mods"),
                })
                {
                    AddInfoCandidate(candidates, Path.Combine(root, folderName));
                    AddInfoCandidate(candidates, Path.Combine(root, normalizedFolderName));
                }

                AddWorkshopInfoCandidates(candidates, dfRoot, GetModValue(data, "steam_file_id", ""));
            }

            return candidates;
        }

        private static void AddInfoCandidate(List<string> candidates, string modPath)
        {
            if (string.IsNullOrWhiteSpace(modPath))
            {
                return;
            }

            string infoPath = Path.Combine(NormalizePath(modPath), "info.txt");
            if (!candidates.Contains(infoPath, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(infoPath);
            }
        }

        private static void AddWorkshopInfoCandidates(List<string> candidates, string dfRoot, string steamId)
        {
            if (string.IsNullOrWhiteSpace(steamId) || steamId == "0")
            {
                return;
            }

            string normalizedRoot = NormalizePath(dfRoot);
            string marker = $"{Path.DirectorySeparatorChar}steamapps{Path.DirectorySeparatorChar}common{Path.DirectorySeparatorChar}";
            int markerIndex = normalizedRoot.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (markerIndex < 0)
            {
                return;
            }

            string steamAppsRoot = normalizedRoot.Substring(0, markerIndex + $"{Path.DirectorySeparatorChar}steamapps".Length);
            string workshopModRoot = Path.Combine(steamAppsRoot, "workshop", "content", "975370", steamId);
            AddInfoCandidate(candidates, workshopModRoot);

            try
            {
                if (!Directory.Exists(workshopModRoot))
                {
                    return;
                }

                foreach (string childDirectory in Directory.GetDirectories(workshopModRoot))
                {
                    AddInfoCandidate(candidates, childDirectory);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DirectoryNotFoundException)
            {
                Console.WriteLine($"Warning: unable to inspect Steam Workshop mod folder {workshopModRoot}: {ex.Message}");
            }
        }

        private static string FindDwarfFortressRoot(string path)
        {
            string normalized = NormalizePath(path);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return "";
            }

            foreach (string marker in new[]
            {
                $"{Path.DirectorySeparatorChar}data{Path.DirectorySeparatorChar}",
                $"{Path.DirectorySeparatorChar}mods{Path.DirectorySeparatorChar}",
            })
            {
                int markerIndex = normalized.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (markerIndex > 0)
                {
                    return normalized.Substring(0, markerIndex);
                }
            }

            return "";
        }

        private static string GetLastPathPart(string path)
        {
            string normalized = NormalizePath(path);
            if (string.IsNullOrEmpty(normalized))
            {
                return "";
            }

            return Path.GetFileName(normalized);
        }

        private static string RemoveTrailingNumericSuffix(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return "";
            }

            return Regex.Replace(NormalizePath(value), @"\s\(\d+\)$", "");
        }

        // Use this mods ID and numvericVersion to create the DFHMod.
        public DFHMod ToDFHMod()
        {
            // DFHack does this to version, visible in the JSON file.
            int version = int.Parse(numericVersion.Replace(".", ""));
            DFHMod mod = new DFHMod(ID, version);
            return mod;
        }

        // Functionally get the ToString/HashCode of this mod as a DFHMod. Mainly used for HashMap keys.
        public string DFHackCompatibleString()
        {
            DFHMod temp = ToDFHMod();
            return temp.ToString();
        }
    }
}
