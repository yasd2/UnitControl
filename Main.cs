using LSPD_First_Response.Mod.API;
using PolicingRedefined.API;
using PolicingRedefined.Backup.Entities;
using Rage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

[assembly: Rage.Attributes.Plugin("UnitControl", Description = "Advanced LSPDFR unit management system", Author = "SilverLaw99")]
public class ManagedUnit
{
    public Ped UnitPed { get; set; }
    public Vehicle UnitVehicle { get; set; }
    public string Callsign { get; set; }
    public string UnitType { get; set; } // e.g., "Police", "Fire", "EMS"
    public string CurrentStatus { get; set; } // e.g., "Standby", "Patrol"
    public int Priority { get; set; }
    public bool FromUltimateBackup { get; set; }


    // Helper to check if both Ped and Vehicle are valid
    public bool IsValid()
    {
        try
        {
            return UnitPed != null && UnitPed.IsValid() &&
                   UnitVehicle != null && UnitVehicle.IsValid();
        }
        catch
        {
            return false;
        }
    }
}

public class UnitControl : Plugin
{
    private UnitControlMenu _menu;
    private List<ManagedUnit> _managedUnits;
    private Dictionary<string, int> _unitPriorities;
    private bool _pluginRunning;
    private string _configPath;
    private List<string> _lastUsedUnits;
    private Dictionary<string, string> _configValues;
    private Random _random;
    private GameFiber _mainLoopFiber;
    private GameFiber _keyDetectionFiber;
    private bool _menuKeyPressed = false;
    private readonly object _unitsLock = new object();

    private readonly object _menuLock = new object();
    private bool _menuNeedsUpdate = false;
    private DateTime _lastMenuUpdate = DateTime.MinValue;

    public override void Initialize()
    {
        Functions.OnOnDutyStateChanged += OnDutyStateChanged;
        Game.LogTrivial("UnitControl: Plugin loaded successfully!");
        _random = new Random(); // Initialize Random instance
    }
    public override void Finally()
    {
        try
        {
            if (_menu != null && _menu.Visible)
            {
                _menu.Close();
            }

            if (_pluginRunning)
            {
                CleanupUnits();
                SaveConfiguration();
            }
            if (_mainLoopFiber != null && _mainLoopFiber.IsAlive)
            {
                _mainLoopFiber.Abort();
            }
            if (_keyDetectionFiber != null && _keyDetectionFiber.IsAlive)
            {
                _keyDetectionFiber.Abort();
            }
            Game.LogTrivial("UnitControl: Plugin unloaded.");
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Cleanup error: {ex.Message}");
        }
    }

    private void OnDutyStateChanged(bool onDuty)
    {
        try
        {
            if (onDuty && !_pluginRunning)
            {
                StartPlugin();
            }
            else if (!onDuty && _pluginRunning)
            {
                StopPlugin();
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error in OnDutyStateChanged: {ex.Message}");
            Game.DisplayNotification("~r~UnitControl: ~w~A critical error occurred during duty state change.");
        }
    }

    private void StartPlugin()
    {
        _pluginRunning = true;
        _managedUnits = new List<ManagedUnit>(); // Initialize managed units list
        _lastUsedUnits = new List<string>();
        _configValues = new Dictionary<string, string>(); // Initialize config storage
        _configPath = Path.Combine("plugins", "LSPDFR", "UnitControl.ini");
        _unitPriorities = new Dictionary<string, int>
        {
            { "Police", 1 },
            { "Fire", 1 },
            { "EMS", 2 },
            { "Tow", 3 },
            { "Coroner", 3 },
            { "AnimalControl", 2 }
        };

        LoadConfiguration();

        _menu = new UnitControlMenu();
        _menu.OnDismissUnits += DismissAllUnits;
        _menu.OnStatusChange += ApplyStatusToSpecificUnit;
        _menu.OnSaveConfig += SaveConfiguration;
        _menu.OnPriorityChange += UpdateUnitTypePriority;
        _menu.OnViewActiveUnits += ShowActiveUnits;
        _menu.OnClearAllStatuses += ClearAllUnitStatuses;
        _menu.OnRequestPRBackup += RequestPRBackup;
        _menu.OnDismissPRBackup += DismissPRBackup;

        LoadMenuSettings();

        _mainLoopFiber = GameFiber.StartNew(MainLoop);
        _keyDetectionFiber = GameFiber.StartNew(KeyDetectionLoop);
        Game.DisplayNotification("~g~UnitControl: ~w~Plugin started! Press ~y~F6~w~ to open menu.");
    }

    private void StopPlugin()
    {
        _pluginRunning = false;
        SaveConfiguration();
        CleanupUnits();

        if (_keyDetectionFiber != null && _keyDetectionFiber.IsAlive)
        {
            _keyDetectionFiber.Abort();
        }

        Game.DisplayNotification("~r~UnitControl: ~w~Plugin stopped.");
    }

    private void KeyDetectionLoop()
    {
        while (_pluginRunning)
        {
            GameFiber.Yield();

            try
            {
                // Check if player is busy (prevents menu from opening/closing during critical actions)
                if (Game.IsPaused || Game.IsScreenFadedOut || !Game.LocalPlayer.Character.IsAlive)
                {
                    _menuKeyPressed = false; // Ensure key state is reset if player becomes busy
                    GameFiber.Sleep(100);
                    continue;
                }

                // Get the menu key from configuration, default to F6
                Keys menuKey = Keys.F6;
                if (_configValues.ContainsKey("MenuHotkey"))
                {
                    string hotkeyString = _configValues["MenuHotkey"].Trim();
                    if (Enum.TryParse(hotkeyString, true, out Keys parsedKey) && Enum.IsDefined(typeof(Keys), parsedKey))
                    {
                        menuKey = parsedKey;
                    }
                    else
                    {
                        hotkeyString = hotkeyString.ToUpper().Replace(" ", "");
                        if (Enum.TryParse(hotkeyString, true, out Keys cleanedKey))
                        {
                            menuKey = cleanedKey;
                        }
                        else
                        {
                            Game.LogTrivial($"UnitControl: Could not parse MenuHotkey '{_configValues["MenuHotkey"]}', using F6 default");
                            menuKey = Keys.F6;
                        }
                    }
                }

                // Check if the menu key is currently pressed
                bool isKeyDown = Game.IsKeyDownRightNow(menuKey);

                // Toggle the menu only on the initial press of the key
                if (isKeyDown && !_menuKeyPressed)
                {
                    _menuKeyPressed = true; // Mark the key as pressed
                    _menu.Toggle();         // Toggle the menu visibility (opens if closed, closes if open)
                    SafeUpdateMenu();       // Update menu content if it just opened
                }
                // Reset the key pressed flag when the key is released
                else if (!isKeyDown)
                {
                    _menuKeyPressed = false;
                }
            }
            catch (Exception ex)
            {
                Game.LogTrivial($"UnitControl: Error in KeyDetectionLoop: {ex.Message}");
            }

            GameFiber.Sleep(10); // Shorter sleep for better responsiveness
        }
    }
    private void SafeUpdateMenu()
    {
        lock (_menuLock)
        {
            if (_menu != null && _menu.Visible && DateTime.Now.Subtract(_lastMenuUpdate).TotalMilliseconds > 1000)
            {
                _menu.UpdateActiveCallsignsMenu(GetActiveCallsigns()); // ✅ Fixed!
                _lastMenuUpdate = DateTime.Now;
            }
        }
    }

    private void MainLoop()
    {
        while (_pluginRunning)
        {
            GameFiber.Yield();

            try
            {
                // Detect nearby backup units instead of spawning
                DetectAllUnits();

                // Monitor active units
                MonitorUnits();

                // Handle auto-return logic
                if (_menu.AutoReturnEnabled)
                {
                    HandleAutoReturn();
                }
            }
            catch (Exception ex)
            {
                Game.LogTrivial($"UnitControl: Error in MainLoop: {ex.Message}");
                Game.DisplayNotification("~r~UnitControl: ~w~A runtime error occurred. Check log for details.");
            }

            GameFiber.Sleep(3000); // Slower loop for detection
        }
    }

    private void LoadConfiguration()
    {
        try
        {
            if (!File.Exists(_configPath))
            {
                CreateDefaultConfig();
                return;
            }

            _configValues.Clear(); // Clear previous config values before loading new ones

            var lines = File.ReadAllLines(_configPath);
            foreach (var line in lines)
            {
                var trimmedLine = line.Trim();

                // Skip empty lines, comments, and section headers
                if (string.IsNullOrWhiteSpace(trimmedLine) ||
                    trimmedLine.StartsWith(";") ||
                    (trimmedLine.StartsWith("[") && trimmedLine.EndsWith("]")))
                {
                    continue;
                }

                // Process key=value pairs
                if (trimmedLine.Contains("="))
                {
                    var parts = trimmedLine.Split(new[] { '=' }, 2);
                    if (parts.Length == 2)
                    {
                        var key = parts[0].Trim();
                        var value = parts[1].Trim();

                        // Remove inline comments (everything after semicolon)
                        if (value.Contains(";"))
                        {
                            value = value.Split(';')[0].Trim();
                        }

                        _configValues[key] = value;

                        // Load last session units
                        if (key == "LastSessionUnits" && !string.IsNullOrEmpty(value))
                        {
                            _lastUsedUnits = value.Split(',').Where(s => !string.IsNullOrEmpty(s.Trim())).Select(s => s.Trim()).ToList();
                        }

                        // Load unit priorities
                        if (_unitPriorities.ContainsKey(key))
                        {
                            if (int.TryParse(value, out int priority))
                            {
                                _unitPriorities[key] = priority;
                            }
                        }
                    }
                }
            }

            Game.LogTrivial("UnitControl: Configuration loaded successfully.");

            // Log the loaded MenuHotkey for debugging
            if (_configValues.ContainsKey("MenuHotkey"))
            {
                Game.LogTrivial($"UnitControl: MenuHotkey loaded as '{_configValues["MenuHotkey"]}'");
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error loading config - {ex.Message}");
            CreateDefaultConfig();
        }
    }

    private void CreateDefaultConfig()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_configPath));

            var defaultConfig = @"[General]
PluginEnabled=true
DebugMode=false

[Keybinds]
MenuHotkey=F6

[AutoReturn]
AutoReturnEnabled=true
AutoReturnDistance=100.0
AutoReturnDelay=10

[UnitPriorities]
Police=1
Fire=1
EMS=2
Tow=3
Coroner=3
AnimalControl=2

[Notifications]
ShowSpawnNotifications=true
ShowStatusChangeNotifications=true
ShowDismissNotifications=true

[UnitDetection]
UnitDetectionRange=150.0
ShowDetectionNotifications=true

[LastSession]";

            File.WriteAllText(_configPath, defaultConfig);

            // Load the default values into _configValues
            _configValues.Clear();
            var lines = defaultConfig.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            foreach (var line in lines)
            {
                var trimmedLine = line.Trim();
                if (trimmedLine.Contains("=") && !trimmedLine.StartsWith(";") && !trimmedLine.StartsWith("["))
                {
                    var parts = trimmedLine.Split(new[] { '=' }, 2);
                    if (parts.Length == 2)
                    {
                        _configValues[parts[0].Trim()] = parts[1].Trim();
                    }
                }
            }

            _lastUsedUnits = _configValues.ContainsKey("LastSessionUnits")
                             ? _configValues["LastSessionUnits"].Split(',').Where(s => !string.IsNullOrEmpty(s)).ToList()
                             : new List<string> { "Police", "EMS" };

            Game.LogTrivial("UnitControl: Default configuration created.");
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error creating default config - {ex.Message}");
        }
    }

    private void LoadMenuSettings()
    {
        try
        {
            _menu.SetAutoReturn(GetConfigBool("AutoReturnEnabled"));
            _menu.SetShowNotifications(GetConfigBool("ShowDetectionNotifications"));
            _menu.SetDebugMode(GetConfigBool("DebugMode"));
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error loading menu settings: {ex.Message}");
        }
    }

    private void SaveConfiguration()
    {
        try
        {
            var configLines = new List<string>();
            var existingLines = File.Exists(_configPath) ? File.ReadAllLines(_configPath).ToList() : new List<string>();

            var processedKeys = new HashSet<string>();

            foreach (var line in existingLines)
            {
                var trimmedLine = line.Trim();
                if (trimmedLine.StartsWith("[") && trimmedLine.EndsWith("]"))
                {
                    configLines.Add(line);
                }
                else if (trimmedLine.Contains("=") && !trimmedLine.StartsWith(";"))
                {
                    var key = trimmedLine.Split('=')[0].Trim();
                    if (!processedKeys.Contains(key))
                    {
                        configLines.Add(line);
                    }
                }
                else
                {
                    configLines.Add(line);
                }
            }

            UpdateConfigLine(configLines, "MenuHotkey", GetConfigString("MenuHotkey", "F6"), "[Keybinds]");
            processedKeys.Add("MenuHotkey");

            UpdateConfigLine(configLines, "AutoReturnEnabled", _menu.AutoReturnEnabled.ToString().ToLower(), "[AutoReturn]");
            processedKeys.Add("AutoReturnEnabled");

            UpdateConfigLine(configLines, "ShowSpawnNotifications", _menu.ShowNotifications.ToString().ToLower(), "[Notifications]");
            processedKeys.Add("ShowSpawnNotifications");
            UpdateConfigLine(configLines, "ShowStatusChangeNotifications", _menu.ShowNotifications.ToString().ToLower(), "[Notifications]");
            processedKeys.Add("ShowStatusChangeNotifications");
            UpdateConfigLine(configLines, "ShowDetectionNotifications", _menu.ShowNotifications.ToString().ToLower(), "[UnitDetection]");
            processedKeys.Add("ShowDetectionNotifications");

            UpdateConfigLine(configLines, "DebugMode", _menu.DebugMode.ToString().ToLower(), "[General]");
            processedKeys.Add("DebugMode");

            foreach (var priority in _unitPriorities)
            {
                UpdateConfigLine(configLines, priority.Key, priority.Value.ToString(), "[UnitPriorities]");
                processedKeys.Add(priority.Key);
            }

            if (!configLines.Any(l => l.Trim() == "[LastSession]"))
            {
                configLines.Add("");
                configLines.Add("[LastSession]");
            }
            UpdateConfigLine(configLines, "LastSessionUnits", string.Join(",", _lastUsedUnits), "[LastSession]");
            processedKeys.Add("LastSessionUnits");
            UpdateConfigLine(configLines, "SessionCount", (GetConfigInt("SessionCount") + 1).ToString(), "[LastSession]");
            processedKeys.Add("SessionCount");

            File.WriteAllLines(_configPath, configLines);
            Game.DisplayNotification("~g~UnitControl: Configuration saved successfully!");
            Game.LogTrivial("UnitControl: Configuration saved successfully.");
        }
        catch (Exception ex)
        {
            Game.DisplayNotification("~r~UnitControl: Error saving configuration!");
            Game.LogTrivial($"UnitControl: Error saving config - {ex.Message}");
        }
    }

    private void UpdateConfigLine(List<string> lines, string key, string value, string section)
    {
        var lineIndex = lines.FindIndex(line => line.Trim().StartsWith(key + "="));
        var newLine = $"{key}={value}";

        if (lineIndex >= 0)
        {
            lines[lineIndex] = newLine;
        }
        else
        {
            var sectionIndex = lines.FindIndex(line => line.Trim() == section);
            if (sectionIndex >= 0)
            {
                lines.Insert(sectionIndex + 1, newLine);
            }
            else
            {
                if (!lines.Any(l => l.Trim() == section))
                {
                    lines.Add("");
                    lines.Add(section);
                }
                lines.Add(newLine);
            }
        }

        _configValues[key] = value;
    }

    private int GetConfigInt(string key, int defaultValue = 0)
    {
        if (_configValues.ContainsKey(key) && int.TryParse(_configValues[key], out int value))
        {
            return value;
        }
        return defaultValue;
    }

    private float GetConfigFloat(string key, float defaultValue = 0f)
    {
        if (_configValues.ContainsKey(key) && float.TryParse(_configValues[key], out float value))
        {
            return value;
        }
        return defaultValue;
    }

    private bool GetConfigBool(string key, bool defaultValue = false)
    {
        if (_configValues.ContainsKey(key))
        {
            return _configValues[key].ToLower() == "true";
        }
        return defaultValue;
    }

    private string GetConfigString(string key, string defaultValue = "")
    {
        if (_configValues.ContainsKey(key))
        {
            return _configValues[key];
        }
        return defaultValue;
    }

    private void MonitorUnits()
    {
        try
        {
            var unitsToRemove = new List<ManagedUnit>();

            foreach (var unit in _managedUnits)
            {
                try
                {
                    if (!unit.IsValid() || unit.UnitPed.IsDead)
                    {
                        unitsToRemove.Add(unit);
                    }
                }
                catch (Exception ex)
                {
                    Game.LogTrivial($"UnitControl: Error checking unit {unit.Callsign}: {ex.Message}");
                    unitsToRemove.Add(unit);
                }
            }

            lock (_unitsLock)
            {
                foreach (var unit in unitsToRemove)
                {
                    _managedUnits.Remove(unit);
                }
            }

            if (unitsToRemove.Count > 0)
            {
                SafeUpdateMenu();
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error monitoring units: {ex.Message}");
        }
    }

    private void HandleAutoReturn()
    {
        try
        {
            if (!Functions.IsCalloutRunning() && _managedUnits.Any())
            {
                var playerPos = Game.LocalPlayer.Character.Position;
                var autoReturnDistance = GetConfigFloat("AutoReturnDistance", 100f);

                foreach (var managedUnit in _managedUnits.ToArray())
                {
                    if (managedUnit.FromUltimateBackup) continue;

                    if (managedUnit.IsValid() && !managedUnit.UnitPed.IsDead)
                    {
                        var distance = Vector3.Distance(managedUnit.UnitPed.Position, playerPos);

                        if (distance > autoReturnDistance)
                        {
                            try
                            {
                                var leavePos = World.GetNextPositionOnStreet(managedUnit.UnitPed.Position.Around(500f));
                                if (leavePos != Vector3.Zero)
                                {
                                    managedUnit.UnitPed.Tasks.DriveToPosition(leavePos, 15f, VehicleDrivingFlags.Normal);

                                    var autoReturnFiber = GameFiber.StartNew(() =>
                                    {
                                        try
                                        {
                                            var delay = GetConfigInt("AutoReturnDelay", 10);
                                            GameFiber.Sleep(delay * 1000);
                                            if (managedUnit.IsValid())
                                            {
                                                managedUnit.UnitPed.Delete();
                                                managedUnit.UnitVehicle.Delete();
                                            }
                                            lock (_unitsLock)
                                            {
                                                _managedUnits.Remove(managedUnit);
                                            }
                                            SafeUpdateMenu();
                                        }
                                        catch (Exception ex)
                                        {
                                            Game.LogTrivial($"UnitControl: Error in auto-return fiber for unit {managedUnit.Callsign}: {ex.Message}");
                                        }
                                    });
                                }
                                else
                                {
                                    Game.LogTrivial($"UnitControl: Failed to find valid leave position for unit {managedUnit.Callsign} during auto-return.");
                                }
                            }
                            catch (Exception ex)
                            {
                                Game.LogTrivial($"UnitControl: Error during auto-return task assignment for unit {managedUnit.Callsign}: {ex.Message}");
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error in HandleAutoReturn: {ex.Message}");
        }
    }

    private void DetectAllUnits()
    {
        try
        {
            var playerPos = Game.LocalPlayer.Character.Position;
            var detectionRange = GetConfigFloat("UnitDetectionRange", 150f);

            // Scan vehicles
            var nearbyVehicles = World.GetAllVehicles()
                .Where(v => v.IsValid() &&
                            Vector3.Distance(v.Position, playerPos) < detectionRange &&
                            IsEmergencyVehicle(v) &&
                            v.Driver != null && v.Driver.IsValid() &&
                            !_managedUnits.Any(u => u.UnitVehicle == v))
                .ToList();

            foreach (var vehicle in nearbyVehicles)
            {
                AddUnitToManagement(vehicle);
            }

            // Scan UB cops
            var nearbyPeds = World.GetAllPeds()
                .Where(p => p.IsValid() &&
                            p.IsAlive &&
                            Vector3.Distance(p.Position, playerPos) < detectionRange &&
                            Functions.IsPedACop(p) &&
                            p.CurrentVehicle != null &&
                            !_managedUnits.Any(u => u.UnitPed == p))
                .ToList();

            foreach (var ped in nearbyPeds)
            {
                var vehicle = ped.CurrentVehicle;

                if (vehicle != null && vehicle.IsValid())
                {
                    // Check if this is a PolicingRedefined backup unit
                    bool isPRBackup = PedAPI.IsPedBackupPed(ped);

                    // Add driver + all passengers in this emergency vehicle
                    var allCrew = new List<Ped> { vehicle.Driver };
                    allCrew.AddRange(vehicle.Passengers);

                    foreach (var officer in allCrew)
                    {
                        if (officer.IsValid() && officer.IsAlive &&
                            Functions.IsPedACop(officer) &&
                            !_managedUnits.Any(u => u.UnitPed == officer))
                        {
                            var unitType = DetermineUnitType(vehicle.Model.Name);
                            var callsign = GenerateCallsign(unitType);

                            var managedUnit = new ManagedUnit
                            {
                                UnitPed = officer,
                                UnitVehicle = vehicle,
                                Callsign = callsign,
                                UnitType = unitType,
                                CurrentStatus = "Responding",
                                Priority = _unitPriorities.ContainsKey(unitType) ? _unitPriorities[unitType] : 1,
                                FromUltimateBackup = !isPRBackup // Mark PR units differently
                            };

                            lock (_unitsLock)
                            {
                                _managedUnits.Add(managedUnit);
                            }
                            SafeUpdateMenu();

                            if (GetConfigBool("ShowDetectionNotifications", true))
                            {
                                string source = isPRBackup ? "PR" : "UB";
                                Game.DisplayNotification($"~g~UnitControl: ~w~{callsign} ({unitType}) [{source}] added to management");
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error detecting units: {ex.Message}");
        }
    }

    private bool IsEmergencyVehicle(Vehicle vehicle)
    {
        var model = vehicle.Model.Name.ToUpper();
        return model.Contains("POLICE") || model.Contains("AMBULANCE") ||
               model.Contains("FIRETRUK") || model.Contains("FBI") ||
               model.Contains("SHERIFF") || model.Contains("PRANGER");
    }

    private string DetermineUnitType(string modelName)
    {
        var model = modelName.ToUpper();

        // Enhanced detection for PolicingRedefined units
        if (model.Contains("POLICE") || model.Contains("SHERIFF") || model.Contains("FBI") ||
            model.Contains("LSPD") || model.Contains("BCSO") || model.Contains("SAHP"))
            return "Police";
        if (model.Contains("AMBULANCE") || model.Contains("EMS"))
            return "EMS";
        if (model.Contains("FIRETRUK") || model.Contains("FIRE"))
            return "Fire";
        if (model.Contains("SWAT") || model.Contains("NOOSE"))
            return "SWAT";
        if (model.Contains("TOW"))
            return "Tow";
        if (model.Contains("CORONER"))
            return "Coroner";

        return "Police"; // Default
    }

    private void AddUnitToManagement(Vehicle vehicle)
    {
        try
        {
            var unitType = DetermineUnitType(vehicle.Model.Name);
            var callsign = GenerateCallsign(unitType);

            var managedUnit = new ManagedUnit
            {
                UnitPed = vehicle.Driver,
                UnitVehicle = vehicle,
                Callsign = callsign,
                UnitType = unitType,
                CurrentStatus = "Responding",
                Priority = _unitPriorities.ContainsKey(unitType) ? _unitPriorities[unitType] : 1
            };

            lock (_unitsLock)
            {
                _managedUnits.Add(managedUnit);
            }
            SafeUpdateMenu();

            if (GetConfigBool("ShowDetectionNotifications", true))
            {
                Game.DisplayNotification($"~g~UnitControl: ~w~{callsign} ({unitType}) added to management");
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error adding unit to management: {ex.Message}");
        }
    }

    private string GenerateCallsign(string unitType)
    {
        try
        {
            string prefix = "";
            switch (unitType)
            {
                case "Police":
                case "SWAT":
                case "K9":
                    prefix = new string[] { "ADAM", "LINCOLN", "SAM", "FRANK", "PAUL" }[_random.Next(5)];
                    break;
                case "Fire":
                    prefix = "ENGINE";
                    break;
                case "EMS":
                    prefix = "MEDIC";
                    break;
                case "Tow":
                    prefix = "TOW";
                    break;
                case "Coroner":
                    prefix = "CORONER";
                    break;
                case "AnimalControl":
                    prefix = "ANIMAL";
                    break;
                case "Helicopter":
                    prefix = "AIR";
                    break;
                default:
                    prefix = "UNIT";
                    break;
            }

            int number = _random.Next(10, 100);
            string callsign = $"{prefix}-{number}";

            while (_managedUnits.Any(u => u.Callsign == callsign))
            {
                number = _random.Next(10, 100);
                callsign = $"{prefix}-{number}";
            }
            return callsign;
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error generating callsign for {unitType}: {ex.Message}");
            return "ERROR-00"; // Fallback callsign
        }
    }

    public void RequestPRBackup(EBackupUnit unitType, EBackupResponseCode responseCode = EBackupResponseCode.Code2)
    {
        try
        {
            bool success = BackupAPI.RequestBackup(unitType, responseCode, true, false, true);

            if (success)
            {
                Game.DisplayNotification($"~g~UnitControl: ~w~Requested {unitType} backup via PolicingRedefined");
                Game.LogTrivial($"UnitControl: Successfully requested {unitType} backup via PR");
            }
            else
            {
                Game.DisplayNotification($"~r~UnitControl: ~w~Failed to request {unitType} backup");
                Game.LogTrivial($"UnitControl: Failed to request {unitType} backup via PR");
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error requesting PR backup: {ex.Message}");
        }
    }

    public void DismissPRBackup()
    {
        try
        {
            BackupAPI.DismissAllBackupUnits(false);
            Game.DisplayNotification("~g~UnitControl: ~w~Dismissed all PolicingRedefined backup units");
            Game.LogTrivial("UnitControl: Dismissed all PR backup units");
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error dismissing PR backup: {ex.Message}");
        }
    }

    private void CleanupUnits()
    {
        try
        {
            if (_managedUnits != null)
            {
                foreach (var managedUnit in _managedUnits.ToArray())
                {
                    try
                    {
                        if (!managedUnit.FromUltimateBackup)
                        {
                            if (managedUnit.UnitPed.IsValid())
                            {
                                managedUnit.UnitPed.Delete();
                            }
                            if (managedUnit.UnitVehicle.IsValid())
                            {
                                managedUnit.UnitVehicle.Delete();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Game.LogTrivial($"UnitControl: Error cleaning up unit {managedUnit.Callsign}: {ex.Message}");
                    }
                }
                _managedUnits.Clear();
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error during CleanupUnits: {ex.Message}");
        }
    }

    public void DismissAllUnits()
    {
        try
        {
            foreach (var unit in _managedUnits.ToArray())
            {
                if (unit.IsValid())
                {
                    try
                    {
                        var exitPos = World.GetNextPositionOnStreet(unit.UnitPed.Position.Around(300f));
                        if (exitPos != Vector3.Zero)
                        {
                            unit.UnitPed.Tasks.DriveToPosition(exitPos, 20f, VehicleDrivingFlags.Normal);
                            GameFiber.StartNew(() =>
                            {
                                try
                                {
                                    GameFiber.Sleep(5000);
                                    if (unit.UnitPed.IsValid())
                                    {
                                        unit.UnitPed.Delete();
                                    }
                                    if (unit.UnitVehicle.IsValid())
                                    {
                                        unit.UnitVehicle.Delete();
                                    }
                                }
                                catch (Exception ex)
                                {
                                    Game.LogTrivial($"UnitControl: Error in dismiss fiber for unit {unit.Callsign}: {ex.Message}");
                                }
                                finally
                                {
                                    lock (_unitsLock)
                                    {
                                        _managedUnits.Remove(unit);
                                    }
                                    SafeUpdateMenu();
                                }
                            });
                        }
                        else
                        {
                            if (!unit.FromUltimateBackup)
                            {
                                unit.UnitPed.Delete();
                                unit.UnitVehicle.Delete();
                            }
                            lock (_unitsLock)
                            {
                                _managedUnits.Remove(unit);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Game.LogTrivial($"UnitControl: Error dismissing unit {unit.Callsign}: {ex.Message}");
                        lock (_unitsLock)
                        {
                            _managedUnits.Remove(unit);
                        }
                    }
                }
                else
                {
                    lock (_unitsLock)
                    {
                        _managedUnits.Remove(unit);
                    }
                }
            }

            SafeUpdateMenu();

            if (GetConfigBool("ShowDismissNotifications"))
                Game.DisplayNotification("~r~UnitControl: ~w~All units dismissed.");
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error in DismissAllUnits: {ex.Message}");
            Game.DisplayNotification("~r~UnitControl: ~w~Error dismissing some units - they may have already despawned.");
        }
    }

    public void UpdateUnitTypePriority(string unitType, int priority)
    {
        try
        {
            if (_unitPriorities.ContainsKey(unitType))
            {
                _unitPriorities[unitType] = priority;
                Game.DisplayNotification($"~b~UnitControl: ~w~Priority for ~y~{unitType}~w~ set to {priority}.");
                Game.LogTrivial($"UnitControl: Priority for {unitType} updated to {priority}");
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error in UpdateUnitTypePriority for {unitType}: {ex.Message}");
            Game.DisplayNotification("~r~UnitControl: ~w~An error occurred updating unit priority. Check log.");
        }
    }

    public void ApplyStatusToSpecificUnit(string callsign, string status)
    {
        try
        {
            ManagedUnit targetUnit = _managedUnits.FirstOrDefault(u => u.Callsign == callsign);
            if (targetUnit != null && targetUnit.IsValid())
            {
                targetUnit.CurrentStatus = status;
                Game.DisplayNotification($"~b~UnitControl: ~w~Status for ~y~{targetUnit.Callsign}~w~ set to ~g~{status}~w~.");
                Game.LogTrivial($"UnitControl: Status for {targetUnit.Callsign} set to {status}");

                try // Inner try-catch for task assignments
                {
                    switch (status.ToLower())
                    {
                        case "standby":
                            targetUnit.UnitPed.Tasks.Clear();
                            targetUnit.UnitPed.Tasks.StandStill(-1);
                            break;
                        case "patrol":
                            var patrolPos = World.GetNextPositionOnStreet(targetUnit.UnitPed.Position.Around(200f));
                            if (patrolPos != Vector3.Zero && Vector3.Distance(patrolPos, targetUnit.UnitPed.Position) > 5f)
                                targetUnit.UnitPed.Tasks.DriveToPosition(patrolPos, 15f, VehicleDrivingFlags.Normal);
                            else Game.LogTrivial($"UnitControl: Failed to find valid patrol position for {targetUnit.Callsign}.");
                            break;
                        case "hold position":
                            targetUnit.UnitPed.Tasks.Clear();
                            targetUnit.UnitPed.Tasks.StandStill(-1);
                            break;
                        case "investigate":
                            var investigatePos = Game.LocalPlayer.Character.Position.Around(30f);
                            if (investigatePos != Vector3.Zero) targetUnit.UnitPed.Tasks.GoStraightToPosition(investigatePos, 1.0f, 2.0f, 0.0f, -1);
                            else Game.LogTrivial($"UnitControl: Failed to find valid investigate position for {targetUnit.Callsign}.");
                            break;
                        case "assist":
                            targetUnit.UnitPed.Tasks.FollowToOffsetFromEntity(Game.LocalPlayer.Character, Vector3.RelativeRight * 2f);
                            break;
                        case "code 1":
                            var code1Pos = World.GetNextPositionOnStreet(targetUnit.UnitPed.Position.Around(75f));
                            if (code1Pos != Vector3.Zero) targetUnit.UnitPed.Tasks.DriveToPosition(code1Pos, 15f, VehicleDrivingFlags.Normal);
                            else Game.LogTrivial($"UnitControl: Failed to find valid code 1 position for {targetUnit.Callsign}.");
                            break;
                        case "code 2":
                            var code2Pos = World.GetNextPositionOnStreet(targetUnit.UnitPed.Position.Around(50f));
                            if (code2Pos != Vector3.Zero) targetUnit.UnitPed.Tasks.DriveToPosition(code2Pos, 20f, VehicleDrivingFlags.Emergency);
                            else Game.LogTrivial($"UnitControl: Failed to find valid code 2 position for {targetUnit.Callsign}.");
                            break;
                        case "code 3":
                            var code3Pos = World.GetNextPositionOnStreet(targetUnit.UnitPed.Position.Around(25f));
                            if (code3Pos != Vector3.Zero) targetUnit.UnitPed.Tasks.DriveToPosition(code3Pos, 30f, VehicleDrivingFlags.Emergency);
                            else Game.LogTrivial($"UnitControl: Failed to find valid code 3 position for {targetUnit.Callsign}.");
                            break;
                        case "return to station":
                            var exitPos = World.GetNextPositionOnStreet(targetUnit.UnitPed.Position.Around(500f));
                            if (exitPos != Vector3.Zero)
                            {
                                targetUnit.UnitPed.Tasks.DriveToPosition(exitPos, 15f, VehicleDrivingFlags.Normal);
                                GameFiber.StartNew(() =>
                                {
                                    try
                                    {
                                        GameFiber.Sleep(5000);
                                        if (targetUnit.IsValid())
                                        {
                                            targetUnit.UnitPed.Delete();
                                            targetUnit.UnitVehicle.Delete();
                                        }
                                        lock (_unitsLock)
                                        {
                                            _managedUnits.Remove(targetUnit);
                                        }
                                        SafeUpdateMenu();
                                    }
                                    catch (Exception ex)
                                    {
                                        Game.LogTrivial($"UnitControl: Error in return to station fiber for unit {targetUnit.Callsign}: {ex.Message}");
                                    }
                                });
                            }
                            else
                            {
                                Game.LogTrivial($"UnitControl: Failed to find valid exit position for unit {targetUnit.Callsign}.");
                            }
                            break;
                    }
                }
                catch (Exception ex)
                {
                    Game.LogTrivial($"UnitControl: Error applying status '{status}' to unit {callsign}: {ex.Message}");
                }
            }
            else
            {
                Game.LogTrivial($"UnitControl: Failed to find managed unit with callsign '{callsign}' to apply status '{status}'.");
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error in ApplyStatusToSpecificUnit for callsign '{callsign}': {ex.Message}");
            Game.DisplayNotification("~r~UnitControl: ~w~An error occurred applying status to unit. Check log.");
        }
    }

    public void ShowActiveUnits()
    {
        try
        {
            var activeUnits = _managedUnits.Where(u => u.IsValid()).ToList();
            int activeCount = activeUnits.Count;

            if (activeCount == 0)
            {
                Game.DisplayNotification("~b~UnitControl: ~w~No active units deployed.");
            }
            else
            {
                // Take up to 5 units and format as a single list
                string unitList = string.Join("\n", activeUnits.Take(5)
                    .Select(u => $"- {u.Callsign} ({u.UnitType}): {u.CurrentStatus}"));

                string message = $"~b~UnitControl: ~w~{activeCount} active units:\n{unitList}";

                if (activeCount > 5)
                    message += $"\n...and {activeCount - 5} more.";

                Game.DisplayNotification(message);
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error in ShowActiveUnits: {ex.Message}");
            Game.DisplayNotification("~r~UnitControl: ~w~An error occurred showing active units. Check log.");
        }
    }

    public void ClearAllUnitStatuses()
    {
        try
        {
            DismissAllUnits();
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error in ClearAllUnitStatuses: {ex.Message}");
            Game.DisplayNotification("~r~UnitControl: ~w~An error occurred clearing statuses. Check log.");
        }
    }

    public List<string> GetActiveCallsigns()
    {
        try
        {
            return _managedUnits.Where(u => u.IsValid()).Select(u => u.Callsign).ToList();
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControl: Error getting active callsigns: {ex.Message}");
            return new List<string>();
        }
    }
}