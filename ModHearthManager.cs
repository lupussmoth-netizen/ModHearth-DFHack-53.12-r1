using ModHearth.UI;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;

namespace ModHearth
{
    /// <summary>
    /// Config class, to store folder information.
    /// </summary>
    [Serializable]
    public class ModHearthConfig
    {
        // Path to DF.exe
        public string DFEXEPath { get; set; } = "";
        public string DFFolderPath => Path.GetDirectoryName(DFEXEPath) ?? "";
        public string ModsPath => Path.Combine(DFFolderPath, "Mods");

        // Should this be in lightmode?
        public int theme { get; set; }

    }

    [Serializable]
    public struct ModProblem
    {
        public string problemThrowerID;
        public string problemID;

        public enum ProblemType
        {
            MissingBefore,
            MissingAfter,
            ConflictPresent
        };

        public ProblemType problemType;

        public ModProblem(string problemThrowerID, string problemID, ProblemType problemType)
        {
            this.problemThrowerID = problemThrowerID;
            this.problemID = problemID;
            this.problemType = problemType;
        }

        public override string ToString()
        {
            switch(problemType)
            {
                case ProblemType.MissingBefore:
                    return $"Mod '{problemThrowerID}' requires mod '{problemID}' to be loaded before it.";
                case ProblemType.MissingAfter:
                    return $"Mod '{problemThrowerID}' requires mod '{problemID}' to be loaded after it.";
                case ProblemType.ConflictPresent:
                    return $"Mod '{problemThrowerID}' is incompatible with mod '{problemID}'.";
            }
            return "";
        }
    }

    public class ModHearthManager
    {
        // Maps strings to ModReferences. The keys match DFHMods.ToString() perfectly. Given a value V, V.ToDFHMod.ToString() returns it's key.
        private Dictionary<string, ModReference> modrefMap;

        // Get a ModReference given a string key.
        public ModReference GetModRef(string key) => modrefMap[key];

        // Get a DFHMod given a string key.
        public DFHMod GetDFHackMod(string key) => modrefMap[key].ToDFHMod();

        // Get a ModReference given a DFHMod key.
        public ModReference GetRefFromDFHMod(DFHMod dfmod) => modrefMap[dfmod.ToString()];

        // The sorted list of enabled DFHmods. This list is modified by the form, and when saved it overwrites the list of a ModPack.
        public List<DFHMod> enabledMods;

        // The unsorted list of disabled DFHmods
        public HashSet<DFHMod> disabledMods;

        // The unsorted list of all available DFHmods
        public HashSet<DFHMod> modPool;

        // Get the currently selected modpack
        public DFHModpack SelectedModlist => modpacks[selectedModlistIndex];

        // List of all modpacks. After a modpack in this list is modified the list is saved to file.
        public List<DFHModpack> modpacks;

        // The index of the currently selected modpack.
        public int selectedModlistIndex;

        // The file config for this class.
        private ModHearthConfig config;

        private sealed class DwarfFortressInstallCandidate
        {
            public string ExePath { get; }
            public string FolderPath { get; }
            public bool HasDfHack { get; }

            public DwarfFortressInstallCandidate(string exePath)
            {
                ExePath = exePath;
                FolderPath = Path.GetDirectoryName(exePath) ?? "";
                HasDfHack = HasDfHackLauncher(FolderPath);
            }

            public override string ToString()
            {
                return HasDfHack ? $"{FolderPath} (DFHack detected)" : FolderPath;
            }
        }

        // Paths.
        private static readonly string configPath = "config.json";
        private static readonly string stylePath = "style.json";

        // Mod problem tracker.
        public List<ModProblem> modproblems;

        public ModHearthManager() 
        {
            Console.WriteLine("Crafting Hearth");

            // Get and load config file, fix if needed.
            AttemptLoadConfig();
            FixConfig();

            // Find all mods and add to the lists.
            FindAllModsDFHackLua();

            // Find DFHModpacks, and fix them if needed.
            FindModpacks();

            // Write some info on found things.
            Console.WriteLine();
            Console.WriteLine($"Found {modrefMap.Count} mods and {modpacks.Count} modlists");
            Console.WriteLine();
        }

        // Run the game.
        public void RunDwarfFortress()
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("\nStarting " + config.DFEXEPath);
            Console.ForegroundColor = ConsoleColor.White;

            ProcessStartInfo processInfo = new ProcessStartInfo();
            processInfo.FileName = config.DFEXEPath;
            processInfo.ErrorDialog = true;
            processInfo.UseShellExecute = false;
            processInfo.RedirectStandardOutput = true;
            processInfo.RedirectStandardError = true;
            processInfo.WorkingDirectory = Path.GetDirectoryName(config.DFEXEPath);

            Process.Start(processInfo);
        }

        //??
        public ModHearthConfig GetConfig()
        {
            return config;
        }

        private void FindAllModsDFHackLua()
        {
            // If game not running, prompt user to run it and force restart.
            if (!DwarfFortressRunning())
            {
                // Only restart if user hits OK.
                Console.WriteLine("DF not running");
                DialogResult result = MessageBox.Show("Please launch dwarf fortress and navigate to the world creation screen. Application will restart when done.", "DF not running", MessageBoxButtons.OKCancel);

                if (result == DialogResult.OK)
                    Process.Start(Application.ExecutablePath);

                // More forceful shutdown.
                MainForm.instance.selfClosing = true;
                Application.Exit();
                Environment.Exit(0);

                // Needed?
                return;
            }

            // Initialize relevant variables.
            modrefMap = new Dictionary<string, ModReference>();
            modPool = new HashSet<DFHMod>();

            // Get all mod folders.
            Console.WriteLine("Finding all mods... ");

            HashSet<Dictionary<string, string>> modData = GetModMemoryData();

            foreach (Dictionary<string, string> modDataEntry in modData)
            {
                // Directory correction.
                modDataEntry["src_dir"] = Path.Combine(config.DFFolderPath, modDataEntry["src_dir"]);

                // Mod setup and registry.
                ModReference modRef = new ModReference(modDataEntry);
                string key = modRef.DFHackCompatibleString();
                Console.WriteLine($"   Mod registered: {modRef.name}.");
                modrefMap.Add(key, modRef);
                modPool.Add(modRef.ToDFHMod());
            }
        }

        // Output a dictionary, that given a modID gets the true version.
        private HashSet<Dictionary<string, string>> GetModMemoryData()
        {
            HashSet<Dictionary<string, string>> modData = new HashSet<Dictionary<string, string>>();

            // Load raw memory data string, and parse it with regex
            string RawModData = LoadModMemoryData();
            string rawOutputPath = Path.Combine(AppContext.BaseDirectory, "dfhack_raw_mod_output.txt");
            File.WriteAllText(rawOutputPath, RawModData);
            Console.WriteLine("--- RAW DFHACK MOD OUTPUT START ---");
            Console.WriteLine(RawModData);
            Console.WriteLine("--- RAW DFHACK MOD OUTPUT END ---");

            if (RawModData.StartsWith("ERROR:"))
            {
                Console.WriteLine("DFHack mod data load failed. No mods were loaded.");
                return modData;
            }

            if (RawModData.StartsWith('0'))
            {
                // Only restart if user hits OK.        
                DialogResult result = MessageBox.Show("Please navigate to the world creation screen. Application will restart when done.", "DF works creation screen not open.", MessageBoxButtons.OKCancel);

                if (result == DialogResult.OK)
                    Process.Start(Application.ExecutablePath);

                // More forceful shutdown.
                MainForm.instance.selfClosing = true;
                Application.Exit();
                Environment.Exit(0);

                // Needed?
                return null;
            }

            // Split into mods, then loop through and extract headers.
            string[] singleModDataPairs = RawModData.Split("___");
            Console.WriteLine("Mods found: " + singleModDataPairs.Length);
            foreach (string simpleModDataPair in singleModDataPairs)
            {
                // Split into headers and non headers. Deserialize headers into dict.
                string[] pairArr = simpleModDataPair.Split(new[] { "===" }, 2, StringSplitOptions.None);
                if (pairArr.Length < 2)
                {
                    Console.WriteLine("Warning: malformed DFHack mod data chunk is missing the expected '===' separator.");
                    Console.WriteLine("Malformed chunk:");
                    Console.WriteLine(simpleModDataPair);
                    continue;
                }

                string[] nonHeaders = pairArr[0].Split('|');
                Dictionary<string, string> headers;
                try
                {
                    headers = JsonSerializer.Deserialize<Dictionary<string, string>>(pairArr[1]);
                }
                catch (JsonException ex)
                {
                    Console.WriteLine("Warning: failed to deserialize DFHack mod header JSON.");
                    Console.WriteLine("JSON:");
                    Console.WriteLine(pairArr[1]);
                    Console.WriteLine("Chunk:");
                    Console.WriteLine(simpleModDataPair);
                    Console.WriteLine("Error: " + ex.Message);
                    continue;
                }

                if (headers == null)
                {
                    Console.WriteLine("Warning: DFHack mod header JSON deserialized to null.");
                    Console.WriteLine("Chunk:");
                    Console.WriteLine(simpleModDataPair);
                    continue;
                }

                ApplyNonHeaderFallbackFields(headers, nonHeaders);

                modData.Add(headers);
                Console.WriteLine("   Mod Found: " + headers.GetValueOrDefault("name", "(unknown)"));
                if (IsDebugTargetMod(headers))
                {
                    Console.WriteLine("   Metadata debug for " + headers.GetValueOrDefault("id", "(unknown)") + ":");
                    foreach (KeyValuePair<string, string> entry in headers.OrderBy(entry => entry.Key))
                    {
                        Console.WriteLine($"      {entry.Key}: {entry.Value}");
                    }
                }

                // To see which headers there are to choose from.
                //foreach (string k in headers.Keys)
                    //Console.WriteLine($"header found. k: {k}, v: {headers[k]}");

            }

            WriteModMetadataDebugFile(modData);

            return modData;
        }

        private bool IsDebugTargetMod(Dictionary<string, string> headers)
        {
            string id = headers.GetValueOrDefault("id", "");
            string name = headers.GetValueOrDefault("name", "");
            return id.Contains("advanced_botanical_orchards", StringComparison.OrdinalIgnoreCase)
                || name.Contains("advanced botanical orchards", StringComparison.OrdinalIgnoreCase);
        }

        private void WriteModMetadataDebugFile(HashSet<Dictionary<string, string>> modData)
        {
            try
            {
                StringBuilder debugText = new StringBuilder();
                foreach (Dictionary<string, string> mod in modData.OrderBy(mod => mod.GetValueOrDefault("id", ""), StringComparer.OrdinalIgnoreCase))
                {
                    debugText.AppendLine("[" + mod.GetValueOrDefault("id", "(unknown)") + "] " + mod.GetValueOrDefault("name", "(unknown)"));
                    foreach (KeyValuePair<string, string> entry in mod.OrderBy(entry => entry.Key))
                    {
                        string value = entry.Value ?? "";
                        if (value.Length > 2000)
                        {
                            value = value.Substring(0, 2000) + "...";
                        }

                        debugText.AppendLine(entry.Key + ": " + value);
                    }

                    debugText.AppendLine();
                }

                File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "dfhack_mod_metadata_debug.txt"), debugText.ToString());
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DirectoryNotFoundException)
            {
                Console.WriteLine("Warning: unable to write DFHack metadata debug file: " + ex.Message);
            }
        }

        private void ApplyNonHeaderFallbackFields(Dictionary<string, string> headers, string[] nonHeaders)
        {
            if (nonHeaders.Length > 0)
                headers.TryAdd("name", nonHeaders[0]);
            if (nonHeaders.Length > 1)
                headers.TryAdd("displayed_version", nonHeaders[1]);
            if (nonHeaders.Length > 2)
                headers.TryAdd("id", nonHeaders[2]);
            if (nonHeaders.Length > 3)
            {
                headers.TryAdd("earliest_compatible_numeric_version", nonHeaders[3]);
                headers.TryAdd("earliest_compat_numeric_version", nonHeaders[3]);
            }
            if (nonHeaders.Length > 4)
                headers.TryAdd("numeric_version", nonHeaders[4]);
            if (nonHeaders.Length > 5)
                headers.TryAdd("src_dir", nonHeaders[5]);

            headers.TryAdd("numeric_version", "1");
            headers.TryAdd("displayed_version", headers.GetValueOrDefault("numeric_version", "1"));
            headers.TryAdd("earliest_compatible_numeric_version", headers.GetValueOrDefault("numeric_version", "1"));
            headers.TryAdd("earliest_compatible_displayed_version", headers.GetValueOrDefault("displayed_version", "1"));
            headers.TryAdd("id", "(unknown)");
            headers.TryAdd("name", headers.GetValueOrDefault("id", "(unknown)"));
            headers.TryAdd("description", "");
            headers.TryAdd("author", "");
            headers.TryAdd("src_dir", "");
            headers.TryAdd("steam_file_id", "0");
            headers.TryAdd("steam_title", "");
            headers.TryAdd("steam_description", "");
        }

        // Use dfhack-run.exe and lua to get raw mod data.
        private string LoadModMemoryData()
        {
            // Get path to lua script.
            string luaPath = Path.Combine(AppContext.BaseDirectory, "GetModMemoryData.lua");
            Console.WriteLine("Using GetModMemoryData.lua: " + luaPath);
            if (!File.Exists(luaPath))
            {
                throw new FileNotFoundException(
                    "Could not find GetModMemoryData.lua beside the ModHearth executable. " +
                    "The Lua script is intentionally loaded from the app base directory to avoid stale scripts from old release folders.\n" +
                    "Expected path:\n" +
                    luaPath,
                    luaPath);
            }

            // Set up dfhack process.
            ProcessStartInfo processStartInfo = CreateDfHackProcessStartInfo(luaPath);

            // Start dfhack process.
            Process process = new Process
            {
                StartInfo = processStartInfo
            };
            process.Start();

            // Get output string.
            string output = process.StandardOutput.ReadToEnd();

            // Wait for the process to exit.
            process.WaitForExit();

            //Console.WriteLine("output:\n" + output);

            return output;
        }

        private ProcessStartInfo CreateDfHackProcessStartInfo(string luaPath)
        {
            // Older DFHack installs place dfhack-run.exe in the DF root; current installs can put it under hack.
            // Check both layouts and use hack as the working directory when running the nested executable.
            string rootDfHackRunPath = Path.Combine(config.DFFolderPath, "dfhack-run.exe");
            if (File.Exists(rootDfHackRunPath))
            {
                return new ProcessStartInfo
                {
                    FileName = rootDfHackRunPath,
                    WorkingDirectory = config.DFFolderPath,
                    Arguments = $"lua -f \"{luaPath}\"",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
            }

            string hackFolderPath = Path.Combine(config.DFFolderPath, "hack");
            string hackDfHackRunPath = Path.Combine(hackFolderPath, "dfhack-run.exe");
            if (File.Exists(hackDfHackRunPath))
            {
                return new ProcessStartInfo
                {
                    FileName = hackDfHackRunPath,
                    WorkingDirectory = hackFolderPath,
                    Arguments = $"lua -f \"{luaPath}\"",
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
            }

            throw new FileNotFoundException(
                "Could not find DFHack launcher. Checked these locations:\n" +
                $"{rootDfHackRunPath}\n" +
                $"{hackDfHackRunPath}\n\n" +
                "Please verify your Dwarf Fortress folder and DFHack installation.");
        }

        // Check if DF is running.
        public bool DwarfFortressRunning()
        {
            foreach(Process process in Process.GetProcesses())
                if (process.ProcessName.Equals("Dwarf Fortress"))
                    return true;
            return false;
        }

        // Alter the current modpack with enabledMods and save modpack list to dfhack file.
        public void SaveCurrentModpack()
        {
            SelectedModlist.modlist = new List<DFHMod>(enabledMods);

            SaveAllModpacks();
        }

        // Save the DFHModpack list to file.
        public void SaveAllModpacks()
        {
            Console.WriteLine("Modlists saved.");

            // Get the path, serialize with right options, and write to file.
            string dfHackModlistPath = Path.Combine(config.DFFolderPath, @"dfhack-config\mod-manager.json");
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                WriteIndented = true // Enable pretty formatting
            };
            string modlistJson = JsonSerializer.Serialize(modpacks, options);
            File.WriteAllText(dfHackModlistPath, modlistJson);
        }

        public void SetSelectedModpack(int index)
        {
            // Regenerate enabled and disabled lists to match newly selected modpack.
            selectedModlistIndex = index;
            SetActiveMods(SelectedModlist.modlist);

            // Find problems with newly selected modpack.
            FindModlistProblems();
        }

        // Changes currently enabled and disabled mods based on the given list.
        // The only time this is called (other than SetSelectedModpack) is when overwriting a modpack due to importing.
        public void SetActiveMods(List<DFHMod> mods)
        {
            enabledMods = new List<DFHMod>();
            disabledMods = new HashSet<DFHMod>(modPool);
            for (int i = 0; i < mods.Count; i++)
            {
                enabledMods.Add(mods[i]);
                disabledMods.Remove(mods[i]);
            }
        }

        // Move a mod from one place to another. Has four cases, depending on source and destination.
        public void MoveMod(ModReference mod, int newIndex, bool sourceLeft, bool destinationLeft)
        {
            // Convert mod to DFHMod.
            DFHMod dfm = mod.ToDFHMod();
            Console.WriteLine($"Mod '{dfm.id}' moved from " + (sourceLeft ? "dis" : "en") + "abled to " + (destinationLeft ? "dis" : "en") + "abled.");

            if (sourceLeft && destinationLeft)
            {
                // Do nothing since the order of disabled mods doesn't matter.
                return;
            }
            else if (!sourceLeft && !destinationLeft)
            {
                // Get the old index of the mod
                int oldIndex = enabledMods.IndexOf(dfm);

                // If the mod is removed from the old index, and it would shift the whole list down, account for that.
                if (oldIndex < newIndex)
                    newIndex--;

                if (oldIndex < 0)
                {
                    Console.WriteLine("Clicking too fast, attempted to disable same mod twice.");
                    return;
                }

                // Remove from old index and insert at the new index (or add if at end of list).
                enabledMods.RemoveAt(oldIndex);
                if (newIndex == enabledMods.Count)
                    enabledMods.Add(dfm);
                else
                    enabledMods.Insert(newIndex, dfm);
            }
            else if (!sourceLeft && destinationLeft)
            {
                // Remove the mod from enabled list, and toss into disabled list (order doesn't matter).
                enabledMods.Remove(dfm);
                disabledMods.Add(dfm);
            }
            else if (sourceLeft && !destinationLeft)
            {
                // Insert/add from disabled to enabled.
                disabledMods.Remove(dfm);
                if (newIndex == enabledMods.Count)
                    enabledMods.Add(dfm);
                else
                    enabledMods.Insert(newIndex, dfm);
            }

            // Refind mod problems since mod order changed.
            FindModlistProblems();
        }

        // Go through modlist and scan for problems.
        // Tuple representing problem has problem mod, int problemType (missing before, missing after, conflict present), and string modID.
        public void FindModlistProblems()
        {
            // Set up list of problems to return.
            modproblems = new List<ModProblem>();

            // Set up a hashset of scanned mods and unscanned mods, for determining load order.
            HashSet<string> scannedModIDs = new HashSet<string>();
            HashSet<string> unscannedModIDs = new HashSet<string>();

            // Add all enabled mod IDs to unscanned.
            foreach (DFHMod dfm in enabledMods)
            {
                unscannedModIDs.Add(dfm.id.ToLower());
            }

            // Loop through enabled mods, doing a mock load.
            for (int i = 0; i < enabledMods.Count; i++)
            {
                DFHMod currentDFM = enabledMods[i];
                ModReference currentMod = GetRefFromDFHMod(currentDFM);

                // Check for problems.
                if (currentMod.problematic)
                {
                    foreach (string beforeID in currentMod.require_before_me)
                        if (!scannedModIDs.Contains(beforeID.ToLower()))
                        {
                            modproblems.Add(new ModProblem(currentDFM.id, beforeID, ModProblem.ProblemType.MissingBefore));
                            //Console.WriteLine("Problem found: missing before mod with ID: " + beforeID + " mod needing is: " + currentDFM.id);
                        }
                    foreach (string afterID in currentMod.require_after_me)
                        if (!unscannedModIDs.Contains(afterID.ToLower()))
                        {
                            modproblems.Add(new ModProblem(currentDFM.id, afterID, ModProblem.ProblemType.MissingAfter));
                            //Console.WriteLine("Problem found: missing after mod with ID: " + afterID + " mod needing is: " + currentDFM.id);
                        }
                    foreach (string conflictID in currentMod.conflicts_with)
                        if (scannedModIDs.Contains(conflictID.ToLower()) || unscannedModIDs.Contains(conflictID.ToLower()) )
                        {
                            modproblems.Add(new ModProblem(currentDFM.id, conflictID, ModProblem.ProblemType.ConflictPresent));
                            //Console.WriteLine("Problem found: conflict present mod with ID: " + conflictID + " mod needing is: " + currentDFM.id);
                        }
                }

                // Move to scanned.
                scannedModIDs.Add(currentDFM.id.ToLower());
                unscannedModIDs.Remove(currentDFM.id.ToLower());
            }
        }

        #region initialization file stuff

        // Find modpacks from dfhack mod-manager config file.
        private void FindModpacks()
        {
            // Get paths and read file. #TODO: handling the file not existing.
            string dfHackModpackPath = Path.Combine(config.DFFolderPath, @"dfhack-config\mod-manager.json");
            string dfHackModpackJson = File.ReadAllText(dfHackModpackPath);
            modpacks = new List<DFHModpack>(JsonSerializer.Deserialize<List<DFHModpack>>(dfHackModpackJson));

            Console.WriteLine();
            Console.WriteLine("Found modlists: ");

            // Handle mods missing.
            bool modMissing = false;
            string missingMessage = $"Some mods missing. \nModlists will be modified to not require lost mods. \nMissing mods: ";
            HashSet<DFHMod> notFound = new HashSet<DFHMod>();

            // If a default modpack exists.
            bool defaultFound = false;

            // Go through modpacks, and go through their modlists, looking for mods that we don't have.
            for (int i = 0; i < modpacks.Count; i++)
            {
                DFHModpack modlist = modpacks[i];

                HashSet<DFHMod> thisListMissingMods = new HashSet<DFHMod>();
                foreach(DFHMod mod in modlist.modlist)
                {
                    if(!modPool.Contains(mod))
                    {
                        modMissing = true;
                        notFound.Add(mod);
                        thisListMissingMods.Add(mod);
                        missingMessage += $"\n{mod}";
                    }
                }
                
                // Remove the missing mods from the modlist.
                foreach(DFHMod m in thisListMissingMods)
                {
                    modlist.modlist.Remove(m);
                }

                // Write out some info on the modpack
                Console.WriteLine("   Name: " + modlist.name);
                Console.WriteLine("   Default: " + modlist.@default);
                Console.WriteLine("   Mods count: " + modlist.modlist.Count);
                Console.WriteLine();

                // If  this is the default modpack, set index to that. 
                if (modlist.@default)
                {
                    SetSelectedModpack(i);
                    defaultFound = true;
                }

                // Set modpacks[i] back to this modpack. #FIXME: why is this necessary? Isn't modpack a reference type?
                modpacks[i] = modlist;
            }

            // Set default as backup.
            if (!defaultFound)
            {
                SetSelectedModpack(0);
                modpacks[0].@default = true;
                SaveAllModpacks();
            }

            // Create default modpack if none present.
            if(modpacks.Count == 0)
            {
                DFHModpack newPack = new DFHModpack(true, new List<DFHMod>(), "Default");
                // FIXME: generate vanilla modpack in a better way than this
                newPack.modlist = GenerateVanillaModlist();

            }

            // Pop up a message notifying the user that the missing mods have been removed.
            if(modMissing)
            {
                MessageBox.Show(missingMessage, "Missing Mods", MessageBoxButtons.OK);
            }
        }

        private static readonly List<string> vanillaModIDList = new List<string>()
            {
                "vanilla_text",
                "vanilla_languages",
                "vanilla_descriptors",
                "vanilla_materials",
                "vanilla_environment",
                "vanilla_plants",
                "vanilla_items",
                "vanilla_buildings",
                "vanilla_bodies",
                "vanilla_creatures",
                "vanilla_entities",
                "vanilla_reactions",
                "vanilla_interactions",
                "vanilla_descriptors_graphics",
                "vanilla_plants_graphics",
                "vanilla_items_graphics",
                "vanilla_buildings_graphics",
                "vanilla_creatures_graphics",
                "vanilla_world_map",
                "vanilla_interface",
                "vanilla_music",
            };

        public bool TryGenerateVanillaModlist(out List<DFHMod> vanillaList, out List<string> missingIds)
        {
            vanillaList = new List<DFHMod>();
            missingIds = new List<string>();

            if (modPool == null || modPool.Count == 0)
            {
                missingIds.AddRange(vanillaModIDList);
                Console.WriteLine("Warning: cannot generate the default vanilla modlist because mod data was not loaded.");
                Console.WriteLine("Missing vanilla mod IDs: " + string.Join(", ", missingIds));
                return false;
            }

            // Get all mods that are probably vanilla.
            Dictionary<string, DFHMod> vanillaPool = new Dictionary<string, DFHMod>(StringComparer.OrdinalIgnoreCase);
            foreach (DFHMod dfm in modPool)
            {
                if (dfm.id.ToLower().Contains("vanilla"))
                {
                    vanillaPool.TryAdd(dfm.id, dfm);
                    Console.WriteLine("added mod with id " +  dfm.id);
                }
            }

            // Load vanilla mods into pack.
            for (int i = 0; i < vanillaModIDList.Count; i++)
            {
                Console.WriteLine("looking for mod with id " + vanillaModIDList[i]);
                if (vanillaPool.TryGetValue(vanillaModIDList[i], out DFHMod vanillaMod))
                {
                    vanillaList.Add(vanillaMod);
                }
                else
                {
                    missingIds.Add(vanillaModIDList[i]);
                }
            }

            if (missingIds.Count > 0)
            {
                vanillaList.Clear();
                Console.WriteLine("Warning: cannot generate the default vanilla modlist because required vanilla mods are missing.");
                Console.WriteLine("Missing vanilla mod IDs: " + string.Join(", ", missingIds));
                return false;
            }

            return true;
        }

        // Generated a vanilla modlist using manually generated mod ID list.
        public List<DFHMod> GenerateVanillaModlist()
        {
            if (TryGenerateVanillaModlist(out List<DFHMod> vanillaList, out _))
            {
                return vanillaList;
            }

            // Return a safe empty list instead of throwing when DFHack/Lua failed to load mod data.
            return vanillaList;
        }

        // Get the theme from config.
        public int GetTheme()
        {
            return config.theme;
        }
        
        // Save the theme to config file.
        public void SetTheme(int theme)
        {
            config.theme = theme;
            SaveConfigFile();
        }


        // Fix the config file if it's broken or missing.
        public void FixConfig()
        {
            // If it's missing create it.
            if (config == null)
                config = new ModHearthConfig();

            if (IsValidDwarfFortressExecutable(config.DFEXEPath))
            {
                Console.WriteLine("Using configured DF path: " + config.DFEXEPath);
                return;
            }

            if (!string.IsNullOrWhiteSpace(config.DFEXEPath))
            {
                Console.WriteLine("Configured DF path is invalid: " + config.DFEXEPath);
            }

            if (TryAutoDetectDwarfFortress(out string detectedPath))
            {
                config.DFEXEPath = detectedPath;
            }
            else
            {
                Console.WriteLine("Config file missing DF path.");
                string newPath = "";
                while (string.IsNullOrEmpty(newPath))
                {
                    newPath = GetDFPath();
                }
                config.DFEXEPath = newPath;
            }

            // Save the fixed config file.
            SaveConfigFile();
        }

        private static bool IsValidDwarfFortressExecutable(string? exePath)
        {
            if (string.IsNullOrWhiteSpace(exePath))
            {
                return false;
            }

            string folderPath = Path.GetDirectoryName(exePath) ?? "";
            return File.Exists(exePath)
                && Path.GetFileName(exePath).Equals("Dwarf Fortress.exe", StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(folderPath)
                && Directory.Exists(Path.Combine(folderPath, "data"));
        }

        private bool TryAutoDetectDwarfFortress(out string detectedPath)
        {
            detectedPath = "";
            List<DwarfFortressInstallCandidate> candidates = FindSteamDwarfFortressCandidates();
            if (candidates.Count == 0)
            {
                Console.WriteLine("No Steam Dwarf Fortress install found automatically.");
                return false;
            }

            if (candidates.Count == 1)
            {
                detectedPath = candidates[0].ExePath;
                Console.WriteLine("Automatically detected Dwarf Fortress: " + detectedPath);
                return true;
            }

            detectedPath = ChooseDwarfFortressCandidate(candidates);
            return !string.IsNullOrEmpty(detectedPath);
        }

        private static List<DwarfFortressInstallCandidate> FindSteamDwarfFortressCandidates()
        {
            List<DwarfFortressInstallCandidate> candidates = new List<DwarfFortressInstallCandidate>();
            foreach (string libraryPath in GetSteamLibraryPaths())
            {
                string exePath = Path.Combine(libraryPath, "steamapps", "common", "Dwarf Fortress", "Dwarf Fortress.exe");
                if (!IsValidDwarfFortressExecutable(exePath))
                {
                    continue;
                }

                if (!candidates.Any(candidate => candidate.ExePath.Equals(exePath, StringComparison.OrdinalIgnoreCase)))
                {
                    candidates.Add(new DwarfFortressInstallCandidate(exePath));
                }
            }

            return candidates
                .OrderByDescending(candidate => candidate.HasDfHack)
                .ThenBy(candidate => candidate.FolderPath, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static List<string> GetSteamLibraryPaths()
        {
            HashSet<string> steamRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string steamRoot in GetSteamInstallPaths())
            {
                AddExistingDirectory(steamRoots, steamRoot);
            }

            HashSet<string> libraryPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string steamRoot in steamRoots)
            {
                AddExistingDirectory(libraryPaths, steamRoot);
                foreach (string libraryPath in ReadSteamLibraryFolders(steamRoot))
                {
                    AddExistingDirectory(libraryPaths, libraryPath);
                }
            }

            return libraryPaths.ToList();
        }

        private static IEnumerable<string> GetSteamInstallPaths()
        {
            foreach (string registryPath in ReadSteamInstallPathsFromRegistry())
            {
                yield return registryPath;
            }

            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrWhiteSpace(programFilesX86))
            {
                yield return Path.Combine(programFilesX86, "Steam");
            }

            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(programFiles))
            {
                yield return Path.Combine(programFiles, "Steam");
            }
        }

        private static IEnumerable<string> ReadSteamInstallPathsFromRegistry()
        {
            string[] subKeyNames =
            {
                @"Software\Valve\Steam",
                @"Software\WOW6432Node\Valve\Steam",
            };

            foreach (string subKeyName in subKeyNames)
            {
                foreach (RegistryKey baseKey in new[] { Registry.CurrentUser, Registry.LocalMachine })
                {
                    using RegistryKey? steamKey = OpenRegistryKeySafely(baseKey, subKeyName);
                    if (steamKey == null)
                    {
                        continue;
                    }

                    foreach (string valueName in new[] { "SteamPath", "InstallPath" })
                    {
                        if (steamKey.GetValue(valueName) is string steamPath && !string.IsNullOrWhiteSpace(steamPath))
                        {
                            yield return NormalizeDirectoryPath(steamPath);
                        }
                    }
                }
            }
        }

        private static RegistryKey? OpenRegistryKeySafely(RegistryKey baseKey, string subKeyName)
        {
            try
            {
                return baseKey.OpenSubKey(subKeyName);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Warning: unable to read Steam registry key {subKeyName}: {ex.Message}");
                return null;
            }
        }

        private static IEnumerable<string> ReadSteamLibraryFolders(string steamRoot)
        {
            string libraryFoldersPath = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(libraryFoldersPath))
            {
                yield break;
            }

            string vdfContent;
            try
            {
                vdfContent = File.ReadAllText(libraryFoldersPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Console.WriteLine($"Warning: unable to read Steam library list {libraryFoldersPath}: {ex.Message}");
                yield break;
            }

            foreach (Match match in Regex.Matches(vdfContent, @"""path""\s+""(?<path>[^""]+)"""))
            {
                yield return NormalizeDirectoryPath(match.Groups["path"].Value);
            }

            foreach (Match match in Regex.Matches(vdfContent, @"^\s*""\d+""\s+""(?<path>(?:[A-Za-z]:|\\\\)[^""]+)""", RegexOptions.Multiline))
            {
                yield return NormalizeDirectoryPath(match.Groups["path"].Value);
            }
        }

        private static void AddExistingDirectory(HashSet<string> paths, string path)
        {
            string normalizedPath = NormalizeDirectoryPath(path);
            if (!string.IsNullOrWhiteSpace(normalizedPath) && Directory.Exists(normalizedPath))
            {
                paths.Add(normalizedPath);
            }
        }

        private static string NormalizeDirectoryPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return "";
            }

            string normalized = path.Trim().Replace("\\\\", "\\").Replace('/', Path.DirectorySeparatorChar);
            normalized = normalized.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            try
            {
                return Path.GetFullPath(normalized);
            }
            catch
            {
                return normalized;
            }
        }

        private static bool HasDfHackLauncher(string folderPath)
        {
            return File.Exists(Path.Combine(folderPath, "dfhack-run.exe"))
                || File.Exists(Path.Combine(folderPath, "hack", "dfhack-run.exe"));
        }

        private string ChooseDwarfFortressCandidate(List<DwarfFortressInstallCandidate> candidates)
        {
            using Form chooser = new Form();
            chooser.Text = "Dwarf Fortress install";
            chooser.StartPosition = FormStartPosition.CenterParent;
            chooser.FormBorderStyle = FormBorderStyle.FixedDialog;
            chooser.MinimizeBox = false;
            chooser.MaximizeBox = false;
            chooser.ClientSize = new Size(720, 260);

            Label label = new Label
            {
                AutoSize = false,
                Text = "Multiple Steam Dwarf Fortress installs were found. Choose one, or cancel to select manually.",
                Location = new Point(12, 12),
                Size = new Size(696, 36),
            };

            ListBox listBox = new ListBox
            {
                Location = new Point(12, 54),
                Size = new Size(696, 150),
                HorizontalScrollbar = true,
            };
            foreach (DwarfFortressInstallCandidate candidate in candidates)
            {
                listBox.Items.Add(candidate);
            }
            listBox.SelectedIndex = 0;

            System.Windows.Forms.Button okButton = new System.Windows.Forms.Button
            {
                Text = "Use Selected",
                DialogResult = DialogResult.OK,
                Location = new Point(480, 218),
                Size = new Size(105, 28),
            };

            System.Windows.Forms.Button cancelButton = new System.Windows.Forms.Button
            {
                Text = "Manual...",
                DialogResult = DialogResult.Cancel,
                Location = new Point(603, 218),
                Size = new Size(105, 28),
            };

            chooser.Controls.Add(label);
            chooser.Controls.Add(listBox);
            chooser.Controls.Add(okButton);
            chooser.Controls.Add(cancelButton);
            chooser.AcceptButton = okButton;
            chooser.CancelButton = cancelButton;

            if (chooser.ShowDialog(MainForm.instance) == DialogResult.OK && listBox.SelectedItem is DwarfFortressInstallCandidate selected)
            {
                Console.WriteLine("Selected detected Dwarf Fortress: " + selected.ExePath);
                return selected.ExePath;
            }

            Console.WriteLine("Automatic detection skipped; falling back to manual DF path selection.");
            return "";
        }

        // Destroy the config file, to be remade.
        public void DestroyConfig()
        {
            if (File.Exists(configPath))
            {
                File.Delete(configPath);
            }
        }

        // Get the path to the dwarf fortress executable from the user.
        private string GetDFPath()
        {
            LocationMessageBox.Show("Please find the path to your Dwarf Fortress.exe.", "DF.exe location", MessageBoxButtons.OK);
            OpenFileDialog dfFileDialog = new OpenFileDialog();
            dfFileDialog.Filter = "Executable files (*.exe)|Dwarf Fortress.exe";
            DialogResult result = dfFileDialog.ShowDialog();
            if (result == DialogResult.OK)
            {
                string selectedFilePath = dfFileDialog.FileName;
                Console.WriteLine("DF path set to: " + selectedFilePath);
                return selectedFilePath;
            }
            return "";
        }

        // Attmempt loading config. If broken or failed, run FixConfig.
        public void AttemptLoadConfig()
        {
            Console.WriteLine("Attempting config file load.");
            try
            {
                if (File.Exists(configPath))
                {
                    Console.WriteLine("Config file found.");
                    string jsonContent = File.ReadAllText(configPath);

                    // Deserialize the JSON content into an object
                    config = JsonSerializer.Deserialize<ModHearthConfig>(jsonContent);

                    if (config == null)
                    {
                        Console.WriteLine("Config file borked.");
                        FixConfig();
                    }
                }
                else
                {
                    Console.WriteLine("Config file missing.");
                    FixConfig();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"An error occurred: {ex.Message}");
                config = null;
                FixConfig();

            }
        }

        // Save the config to file.
        public void SaveConfigFile()
        {
            Console.WriteLine("Config saved.");
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                WriteIndented = true // Enable pretty formatting
            };
            string jsonContent = JsonSerializer.Serialize(config);
            File.WriteAllText(configPath, jsonContent);
        }

        // Try to load style file.
        public Style LoadStyle()
        {
            Style style = new Style();

            try
            {
                if (File.Exists(stylePath))
                {
                    Console.WriteLine("Style file found.");
                    string jsonContent = File.ReadAllText(stylePath);

                    // Deserialize the JSON content into an object
                    Style foundStyle = JsonSerializer.Deserialize<Style>(jsonContent);

                    // If broken, save working one, otherwise, use found one.
                    if (foundStyle == null)
                    {
                        Console.WriteLine("Style file borked. Style regenerated.");
                        style = Style.lightModeStyle();
                        SaveStyle(style);
                    }
                    else
                    {
                        style = foundStyle;
                    }
                }
                else
                {
                    Console.WriteLine("Style file missing. New style reated.");
                    style = Style.lightModeStyle();
                    SaveStyle(style);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"An error occurred: {ex.Message}");
            }


            // Set global instance and return.
            Style.instance = style;
            return style;
        } 

        // Save the style to file.
        private void SaveStyle(Style style)
        {
            Console.WriteLine("Style saved.");
            JsonSerializerOptions options = new JsonSerializerOptions
            {
                WriteIndented = true // Enable pretty formatting
            };
            string jsonContent = JsonSerializer.Serialize(style, options);
            File.WriteAllText(stylePath, jsonContent);
        }
        #endregion
    }
}
