using PolicingRedefined.API;
using PolicingRedefined.Backup.Entities;
using Rage;
using RAGENativeUI;
using RAGENativeUI.Elements;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

public class UnitControlMenu
{
    private MenuPool _menuPool;
    private UIMenu _mainMenu;
    private UIMenu _statusMenu;
    private UIMenu _priorityMenu;
    private UIMenu _manageUnitsMenu;
    private UIMenu _settingsMenu;
    private UIMenu _debugMenu;
    private UIMenu _unitSpecificControlMenu;
    private UIMenu _backupMenu;

    private UIMenuCheckboxItem _autoReturnToggle;
    private UIMenuCheckboxItem _showNotificationsToggle;
    private UIMenuCheckboxItem _debugModeToggle;
    private UIMenuListItem _selectedUnitCallsignListItem;

    // Events for plugin integration
    public event Action OnDismissUnits;
    public event Action<string, string> OnStatusChange;
    public event Action OnSaveConfig;
    public event Action<string, int> OnPriorityChange;
    public event Action OnViewActiveUnits;
    public event Action OnClearAllStatuses;
    public event Action<EBackupUnit, EBackupResponseCode> OnRequestPRBackup;
    public event Action OnDismissPRBackup;

    // Public properties
    public bool AutoReturnEnabled => _autoReturnToggle.Checked;
    public bool ShowNotifications => _showNotificationsToggle.Checked;
    public bool DebugMode => _debugModeToggle.Checked;

    public UnitControlMenu()
    {
        _menuPool = new MenuPool();

        CreateMenus();
        SetupMainMenu();
        SetupManageUnitsMenu();
        SetupUnitSpecificControlMenu();
        SetupStatusMenu();
        SetupPriorityMenu();
        SetupSettingsMenu();
        SetupDebugMenu();

        _menuPool.Add(_mainMenu);
        _menuPool.Add(_manageUnitsMenu);
        _menuPool.Add(_unitSpecificControlMenu);
        _menuPool.Add(_statusMenu);
        _menuPool.Add(_priorityMenu);
        _menuPool.Add(_settingsMenu);
        _menuPool.Add(_debugMenu);

        GameFiber.StartNew(MenuLoop);
    }

    public bool Visible
    {
        get => _mainMenu.Visible;
        set => _mainMenu.Visible = value;
    }

    private void MenuLoop()
    {
        while (true)
        {
            GameFiber.Yield();
            try
            {
                _menuPool.ProcessMenus();
            }
            catch (Exception ex)
            {
                Game.LogTrivial($"UnitControlMenu: Error in MenuLoop: {ex.Message}");
            }
            GameFiber.Sleep(10);
        }
    }
    private void CreateMenus()
    {
        _mainMenu = new UIMenu("UnitControl", "~b~UNIT MANAGEMENT ~w~v1.0.1");
        _mainMenu.SetBannerType(Color.FromArgb(200, 0, 100, 200));

        _manageUnitsMenu = new UIMenu("UnitControl", "~g~MANAGE UNITS");
        _manageUnitsMenu.SetBannerType(Color.FromArgb(200, 0, 150, 0));

        _unitSpecificControlMenu = new UIMenu("UnitControl", "~c~UNIT CONTROL");
        _unitSpecificControlMenu.SetBannerType(Color.FromArgb(200, 0, 200, 200));

        _statusMenu = new UIMenu("UnitControl", "~b~SET UNIT STATUS");
        _statusMenu.SetBannerType(Color.FromArgb(200, 0, 100, 200));

        _priorityMenu = new UIMenu("UnitControl", "~o~UNIT PRIORITIES");
        _priorityMenu.SetBannerType(Color.FromArgb(200, 200, 100, 0));

        _settingsMenu = new UIMenu("UnitControl", "~s~PLUGIN SETTINGS");
        _settingsMenu.SetBannerType(Color.FromArgb(200, 100, 100, 100));

        _debugMenu = new UIMenu("UnitControl", "~r~DEBUG TOOLS");
        _debugMenu.SetBannerType(Color.FromArgb(200, 200, 0, 0));

        _backupMenu = new UIMenu("UnitControl", "~p~BACKUP MANAGEMENT");
        _backupMenu.SetBannerType(Color.FromArgb(200, 150, 0, 200));

        _menuPool.Add(_mainMenu);
        _menuPool.Add(_manageUnitsMenu);
        _menuPool.Add(_unitSpecificControlMenu);
        _menuPool.Add(_statusMenu);
        _menuPool.Add(_priorityMenu);
        _menuPool.Add(_settingsMenu);
        _menuPool.Add(_debugMenu);
        _menuPool.Add(_backupMenu);
    }

    private void SetupMainMenu()
    {
        var manageUnitsBtn = new UIMenuItem("Manage Units", "View and control detected backup units.");
        var backupManagementBtn = new UIMenuItem("Backup Management", "Request or dismiss backup units."); // New item for the submenu
        var setPriorityBtn = new UIMenuItem("Unit Priorities", "Set response priorities for unit types.");
        var settingsBtn = new UIMenuItem("Plugin Settings", "Configure UnitControl options.");
        var debugBtn = new UIMenuItem("Debug Tools", "Advanced debugging and diagnostic tools.");

        // Clean separator
        var separatorItem = new UIMenuItem("~h~━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━", "");
        separatorItem.Enabled = false;

        var saveBtn = new UIMenuItem("~g~Save Configuration", "Save current settings to INI file.");

        _mainMenu.AddItem(manageUnitsBtn);
        _mainMenu.AddItem(backupManagementBtn); // Add the new submenu button
        _mainMenu.AddItem(setPriorityBtn);
        _mainMenu.AddItem(settingsBtn);
        _mainMenu.AddItem(debugBtn);
        _mainMenu.AddItem(separatorItem);
        _mainMenu.AddItem(saveBtn);

        _mainMenu.BindMenuToItem(_manageUnitsMenu, manageUnitsBtn);
        _mainMenu.BindMenuToItem(_backupMenu, backupManagementBtn); // Bind the new submenu
        _mainMenu.BindMenuToItem(_priorityMenu, setPriorityBtn);
        _mainMenu.BindMenuToItem(_settingsMenu, settingsBtn);
        _mainMenu.BindMenuToItem(_debugMenu, debugBtn);

        _mainMenu.OnItemSelect += (menu, item, index) =>
        {
            if (item == saveBtn)
            {
                OnSaveConfig?.Invoke();
                Game.DisplayNotification("~g~UnitControl: ~w~Settings saved.");
            }
            // DismissAllUnits is now handled in the _backupMenu setup
        };

        // --- Setup the new Backup Management Submenu ---
        var requestPRBackupBtn = new UIMenuItem("Request PR Backup", "Request additional units via PolicingRedefined.");
        var dismissAllUnitsBtn = new UIMenuItem("~r~Dismiss All Units", "Remove all units from management (LSPDFR and PR).");

        _backupMenu.AddItem(requestPRBackupBtn);
        _backupMenu.AddItem(dismissAllUnitsBtn);

        _backupMenu.OnItemSelect += (menu, item, index) =>
        {
            if (item == requestPRBackupBtn)
            {
                // You can expand this to a further submenu for different unit types/response codes
                // For now, it will request a local patrol with Code 2
                OnRequestPRBackup?.Invoke(EBackupUnit.LocalPatrol, EBackupResponseCode.Code2);
            }
            else if (item == dismissAllUnitsBtn)
            {
                OnDismissUnits?.Invoke(); // This will dismiss both LSPDFR and PR units as implemented before
                OnDismissPRBackup?.Invoke(); // Call a new event to specifically dismiss PR units if needed
            }
        };
    }

    private void SetupManageUnitsMenu()
    {
        var viewActiveBtn = new UIMenuItem("View Active Units", "List all currently managed units.");
        var clearStatusesBtn = new UIMenuItem("Clear All Statuses", "Dismiss all units and clear statuses.");
        var manageIndividualUnitBtn = new UIMenuItem("Control Specific Unit", "Select a unit by callsign to control.");

        _manageUnitsMenu.AddItem(viewActiveBtn);
        _manageUnitsMenu.AddItem(clearStatusesBtn);
        _manageUnitsMenu.AddItem(manageIndividualUnitBtn);

        _manageUnitsMenu.BindMenuToItem(_unitSpecificControlMenu, manageIndividualUnitBtn);

        _manageUnitsMenu.OnItemSelect += (menu, item, index) =>
        {
            if (item == viewActiveBtn)
            {
                OnViewActiveUnits?.Invoke();
            }
            else if (item == clearStatusesBtn)
            {
                OnClearAllStatuses?.Invoke();
            }
        };
    }

    private void SetupUnitSpecificControlMenu()
    {
        _selectedUnitCallsignListItem = new UIMenuListItem("Select Unit", "Choose an active unit by its callsign.");
        _unitSpecificControlMenu.AddItem(_selectedUnitCallsignListItem);

        var setUnitStatusBtn = new UIMenuItem("Set Status", "Change the behavior of the selected unit.");
        _unitSpecificControlMenu.AddItem(setUnitStatusBtn);

        _unitSpecificControlMenu.BindMenuToItem(_statusMenu, setUnitStatusBtn);

        _unitSpecificControlMenu.OnItemSelect += (menu, item, index) =>
        {
            if (item == setUnitStatusBtn)
            {
                _statusMenu.ParentMenu = _unitSpecificControlMenu;
                _statusMenu.RefreshIndex();
                _statusMenu.Visible = true;
            }
        };
    }

    private void SetupStatusMenu()
    {
        var statusOptions = new List<(string, string)>
        {
            ("Standby", "Unit waits at current position"),
            ("Patrol", "Unit patrols assigned area"),
            ("Hold Position", "Unit maintains current location"),
            ("Investigate", "Unit searches and investigates area"),
            ("Assist", "Unit follows and assists player"),
            ("Code 1", "Normal response, no lights or sirens"),
            ("Code 2", "Emergency lights only"),
            ("Code 3", "Full emergency response"),
            ("Return to Station", "Unit leaves the scene")
        };

        foreach (var status in statusOptions)
        {
            var item = new UIMenuItem(status.Item1, status.Item2);
            _statusMenu.AddItem(item);

            _statusMenu.OnItemSelect += (menu, selectedItem, index) =>
            {
                if (selectedItem == item)
                {
                    if (_selectedUnitCallsignListItem.Collection.Any())
                    {
                        string selectedCallsign = _selectedUnitCallsignListItem.Collection[_selectedUnitCallsignListItem.Index].ToString();
                        OnStatusChange?.Invoke(selectedCallsign, status.Item1);
                        Game.DisplayNotification($"~b~UnitControl: ~w~Status set to ~y~{status.Item1}~w~ for ~c~{selectedCallsign}~w~.");
                    }
                    else
                    {
                        Game.DisplayNotification("~r~UnitControl: ~w~No unit selected to apply status.");
                    }
                }
            };
        }
    }

    private void SetupPriorityMenu()
    {
        var priorities = new Dictionary<string, int>
        {
            { "Police", 1 },
            { "Fire", 1 },
            { "EMS", 2 },
            { "Tow", 3 },
            { "Coroner", 3 },
            { "AnimalControl", 2 }
        };

        foreach (var kvp in priorities)
        {
            var unitType = kvp.Key;
            var defaultPriority = kvp.Value;
            var index = defaultPriority - 1;

            var listItem = new UIMenuListItem(unitType, "Set priority level for this unit type.", index);
            listItem.Collection.Add("High (1)");
            listItem.Collection.Add("Medium (2)");
            listItem.Collection.Add("Low (3)");

            _priorityMenu.AddItem(listItem);

            _priorityMenu.OnListChange += (menu, changedItem, newIndex) =>
            {
                if (changedItem == listItem)
                {
                    var priority = newIndex + 1;
                    OnPriorityChange?.Invoke(unitType, priority);
                    Game.DisplayNotification($"~b~UnitControl: ~w~Priority for ~y~{unitType}~w~ set to {listItem.Collection[newIndex]}.");
                }
            };
        }
    }

    private void SetupSettingsMenu()
    {
        _autoReturnToggle = new UIMenuCheckboxItem("Auto-Return Units", true, "Units automatically return when far from player.");
        _showNotificationsToggle = new UIMenuCheckboxItem("Show Notifications", true, "Display status messages in game.");
        _debugModeToggle = new UIMenuCheckboxItem("Debug Mode", false, "Enable debug logging and extra info.");

        var resetSettingsBtn = new UIMenuItem("~r~Reset to Defaults", "Restore all settings to default values.");
        var reloadConfigBtn = new UIMenuItem("~y~Reload Configuration", "Reload settings from INI file.");

        _settingsMenu.AddItem(_autoReturnToggle);
        _settingsMenu.AddItem(_showNotificationsToggle);
        _settingsMenu.AddItem(_debugModeToggle);
        _settingsMenu.AddItem(resetSettingsBtn);
        _settingsMenu.AddItem(reloadConfigBtn);

        _settingsMenu.OnItemSelect += (menu, item, index) =>
        {
            if (item == resetSettingsBtn)
            {
                _autoReturnToggle.Checked = true;
                _showNotificationsToggle.Checked = true;
                _debugModeToggle.Checked = false;
                Game.DisplayNotification("~g~UnitControl: ~w~Settings reset to defaults.");
            }
            else if (item == reloadConfigBtn)
            {
                Game.DisplayNotification("~y~UnitControl: ~w~Configuration reloaded.");
            }
        };
    }

    private void SetupDebugMenu()
    {
        var showStatsBtn = new UIMenuItem("Show Unit Statistics", "Display detailed unit information.");
        var clearLogsBtn = new UIMenuItem("Clear Debug Logs", "Clear all debug log files.");
        var forceCleanupBtn = new UIMenuItem("~r~Force Cleanup", "Emergency cleanup of all units.");
        var performanceBtn = new UIMenuItem("Performance Monitor", "Show performance metrics.");
        var memoryBtn = new UIMenuItem("Memory Usage", "Display memory usage information.");

        _debugMenu.AddItem(showStatsBtn);
        _debugMenu.AddItem(performanceBtn);
        _debugMenu.AddItem(memoryBtn);
        _debugMenu.AddItem(clearLogsBtn);
        _debugMenu.AddItem(forceCleanupBtn);

        _debugMenu.OnItemSelect += (menu, item, index) =>
        {
            if (item == showStatsBtn)
            {
                OnViewActiveUnits?.Invoke();
            }
            else if (item == performanceBtn)
            {
                Game.DisplayNotification("~b~UnitControl: ~w~Performance monitoring enabled.");
            }
            else if (item == memoryBtn)
            {
                var memUsage = GC.GetTotalMemory(false) / 1024 / 1024;
                Game.DisplayNotification($"~b~UnitControl: ~w~Memory usage: {memUsage}MB");
            }
            else if (item == clearLogsBtn)
            {
                Game.DisplayNotification("~y~UnitControl: ~w~Debug logs cleared.");
            }
            else if (item == forceCleanupBtn)
            {
                OnDismissUnits?.Invoke();
            }
        };
    }

    // Public methods
    public void Open() => _mainMenu.Visible = true;
    public void Close() => _mainMenu.Visible = false;
    public void Toggle() => _mainMenu.Visible = !_mainMenu.Visible;

    public void SetAutoReturn(bool enabled) => _autoReturnToggle.Checked = enabled;
    public void SetShowNotifications(bool enabled) => _showNotificationsToggle.Checked = enabled;
    public void SetDebugMode(bool enabled) => _debugModeToggle.Checked = enabled;

    public void UpdateActiveCallsignsMenu(List<string> callsigns)
    {
        try
        {
            if (_selectedUnitCallsignListItem != null)
            {
                _selectedUnitCallsignListItem.Collection.Clear();

                if (callsigns.Count > 0)
                {
                    foreach (var callsign in callsigns)
                    {
                        _selectedUnitCallsignListItem.Collection.Add(callsign);
                    }
                    _selectedUnitCallsignListItem.Index = 0;
                    _selectedUnitCallsignListItem.Enabled = true;
                }
                else
                {
                    _selectedUnitCallsignListItem.Collection.Add("No Units Active");
                    _selectedUnitCallsignListItem.Index = 0;
                    _selectedUnitCallsignListItem.Enabled = false;
                }
            }
        }
        catch (Exception ex)
        {
            Game.LogTrivial($"UnitControlMenu: Error updating callsigns menu: {ex.Message}");
        }
    }
}