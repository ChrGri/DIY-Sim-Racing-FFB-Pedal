using log4net.Plugin;
using Newtonsoft.Json;
using SimHub.Plugins;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DiyFfbPedal
{
    public partial class DIY_FFB_Pedal : SimHub.Plugins.IPlugin, IDataPlugin, IWPFSettingsV2
    {
        public class ProfileService
        {
            public ObservableCollection<ProfileListItem> ProfileList { get; set; } = new ObservableCollection<ProfileListItem>();

            private Dictionary<string, ProfileDictionaryStruct> _bindLookup;
            private DIY_FFB_Pedal _plugin;
            private string _lastMatchedKey = string.Empty;
            public bool[] GamePofileConfigChange_b = new bool[3] { false, false, false };
            public string[] GameConfigPathBuffer = new string[3] { string.Empty, string.Empty , string.Empty };
            public DAP_config_st[] ConfigBuffer = new DAP_config_st[3];
            public string CurrentGameProfile = string.Empty;
            public struct ProfileDictionaryStruct
            {
                public string FullPath;
                public ProfileListItem ProfileListItem;
            }
            public ProfileService(DIY_FFB_Pedal Plugin)
            {
                ProfileList.CollectionChanged += ProfileList_CollectionChanged;
                RebuildLookupDictionary();
                _plugin = Plugin;
            }
            private void ProfileList_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
            {
                RebuildLookupDictionary();
            }

            private void RebuildLookupDictionary()
            {
                _bindLookup = new Dictionary<string, ProfileDictionaryStruct>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in ProfileList)
                {
                    try
                    {
                        DAP_system_profile_cls tempProfile = LoadProfileFromJsonFile(item.FullPath);
                        ProfileDictionaryStruct tempStruct = new ProfileDictionaryStruct
                        {
                            FullPath = item.FullPath,
                            ProfileListItem = item
                        };
                        string keyName = (tempProfile.BindGameOrCar ?? string.Empty).Trim();

                        if (!string.IsNullOrEmpty(keyName) && !_bindLookup.ContainsKey(keyName))
                        {
                            _bindLookup.Add(keyName, tempStruct);
                        }
                    }
                    catch (Exception ex)
                    {
                        SimHub.Logging.Current.Error($"Profile load error: {ex.Message}");
                        throw;
                    }
                }
            }

            public ProfileDictionaryStruct GetProfileByKeyFast(string key)
            {
                if (string.IsNullOrWhiteSpace(key))
                {
                    return new ProfileDictionaryStruct { FullPath = string.Empty, ProfileListItem = new ProfileListItem() };
                }

                if (_bindLookup.TryGetValue(key.Trim(), out ProfileDictionaryStruct profileItem))
                {
                    return profileItem;
                }
                return new ProfileDictionaryStruct { FullPath = string.Empty, ProfileListItem = new ProfileListItem() };
            }

            public void ApplyProfileAuto(string gameName, string carId)
            {
                string matchedKey = null;
                ProfileDictionaryStruct profileItem = default;
                bool isCarMatch = false;

                // Match CarID first; only fall back to Game if CarID does not match.
                if (!string.IsNullOrWhiteSpace(carId))
                {
                    profileItem = GetProfileByKeyFast(carId);
                    if (!string.IsNullOrEmpty(profileItem.FullPath))
                    {
                        matchedKey = carId;
                        isCarMatch = true;
                    }
                }

                if (!isCarMatch && !string.IsNullOrWhiteSpace(gameName))
                {
                    profileItem = GetProfileByKeyFast(gameName);
                    if (!string.IsNullOrEmpty(profileItem.FullPath))
                    {
                        matchedKey = gameName;
                    }
                }

                if (string.IsNullOrEmpty(matchedKey) || matchedKey == _lastMatchedKey)
                {
                    return;
                }

                _lastMatchedKey = matchedKey;
                string profilePath = profileItem.FullPath;
                if (!File.Exists(profilePath))
                {
                    return;
                }

                var item = ProfileList.FirstOrDefault(founditem => founditem.FullPath == profilePath);
                if (item != null)
                {
                    _plugin._calculations.ProfileEditing = item.FileName;
                }

                if (isCarMatch)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        GamePofileConfigChange_b[i] = false;
                    }
                    ApplyProfile(profilePath);
                    UpdateProfileUi(item);
                    UpdateProfileLabelDefaultAndEditing();
                    if (item != null && _plugin.wpfHandle != null)
                    {
                        _plugin.wpfHandle.ToastNotification("Profile Applied", $"Profile:{item.ListNameOrig} for Car:{matchedKey} applied.");
                    }
                }
                else
                {
                    ApplyProfileForGame(profilePath);
                    if (item != null)
                    {
                        CurrentGameProfile = item.FileName;
                    }
                    UpdateProfileUi(item);
                    UpdateProfileLabelDefaultAndEditing();
                    if (item != null && _plugin.wpfHandle != null)
                    {
                        _plugin.wpfHandle.ToastNotification("Profile Applied", $"Profile:{item.ListNameOrig} for Game:{matchedKey} applied.");
                    }
                }
            }

            public DAP_system_profile_cls LoadProfileFromJsonFile(string filePath)
            {
                if (!File.Exists(filePath))
                {
                    //return new Profile();
                }

                try
                {
                    string jsonString = File.ReadAllText(filePath, Encoding.UTF8);
                    DAP_system_profile_cls data = (DAP_system_profile_cls)JsonConvert.DeserializeObject(jsonString, typeof(DAP_system_profile_cls));
                    return data != null ? data : new DAP_system_profile_cls();

                }
                catch (Exception ex)
                {
                    SimHub.Logging.Current.Error($"json read error, return new Profile: {ex.Message}");
                    return new DAP_system_profile_cls();
                }
            }
            public void ApplyProfile(string profilePath)
            {
                DAP_system_profile_cls tmpProfile = LoadProfileFromJsonFile(profilePath);
                for (int i = 0; i < 3; i++)
                {
                    if (!string.IsNullOrEmpty(tmpProfile.ConfigPath[i]) && File.Exists(tmpProfile.ConfigPath[i]))
                    {
                        DAP_config_st tmpConfig = _plugin.ConfigService.ReadConfig(tmpProfile.ConfigPath[i]);
                        if (_plugin.HardwareGuard != null) tmpConfig = _plugin.HardwareGuard.Protect(i, tmpConfig);
                        if (_plugin.wpfHandle != null)
                        {
                            _plugin.wpfHandle.dap_config_st[i] = tmpConfig;
                        }
                        _plugin.SendConfigWithoutSaveToEEPROM(tmpConfig, (byte)i);
                        var matchedConfig = _plugin.ConfigService.ConfigList.FirstOrDefault(item =>
                            string.Equals(item.FullPath, tmpProfile.ConfigPath[i], StringComparison.OrdinalIgnoreCase));
                        if (matchedConfig != null)
                        {
                            _plugin._calculations.ConfigEditing[i] = matchedConfig.FileName;
                        }
                        _plugin._calculations.IsModifiedConfigNotSave[i] = false;
                        _plugin.ConfigLiveService?.BeginApplyConfig();
                        //System.Threading.Thread.Sleep(100);
                    }
                    ApplyProfileEffects(tmpProfile, i);
                    ApplyProfileScripts(tmpProfile, i);
                }
                RefreshScriptsUi();
                
                _plugin.ConfigService.UpdateConfigLabelDefaultAndEditing();
                //wpfHandle.updateTheGuiFromConfig();
            }
            public void ApplyProfileForGame(string profilePath)
            {
                DAP_system_profile_cls tmpProfile = LoadProfileFromJsonFile(profilePath);
                for (int i = 0; i < 3; i++)
                {
                    if (tmpProfile.ConfigPath[i] != "" && File.Exists(tmpProfile.ConfigPath[i]))
                    {
                        DAP_config_st tmpConfig = _plugin.ConfigService.ReadConfig(tmpProfile.ConfigPath[i]);
                        // automatic game switch: keep hardware silently, no toast while driving
                        if (_plugin.HardwareGuard != null) tmpConfig = _plugin.HardwareGuard.Protect(i, tmpConfig, notify: false);
                        ConfigBuffer[i] = tmpConfig;
                        GameConfigPathBuffer[i] = tmpProfile.ConfigPath[i];
                        GamePofileConfigChange_b[i] = true;
                        _plugin._calculations.IsModifiedConfigNotSave[i] = false;
                        _plugin.ConfigLiveService?.BeginApplyConfig();
                        /*
                        _plugin.wpfHandle.dap_config_st[i] = tmpConfig;
                        _plugin.SendConfigWithoutSaveToEEPROM(tmpConfig, (byte)i);
                        _plugin._calculations.ConfigEditing[i] = _plugin.ConfigService.ConfigList.FirstOrDefault(item => item.FullPath == tmpProfile.ConfigPath[i]).FileName;
                        */

                        //System.Threading.Thread.Sleep(100);
                    }
                    ApplyProfileEffects(tmpProfile, i);
                    ApplyProfileScripts(tmpProfile, i);
                }
                RefreshScriptsUi();
                _plugin.ConfigService.UpdateConfigLabelDefaultAndEditing();
                //wpfHandle.updateTheGuiFromConfig();
            }

            private void ApplyProfileEffects(DAP_system_profile_cls profile, int pedal)
            {
                if (profile?.Effects == null || pedal < 0 || pedal >= profile.Effects.Length || profile.Effects[pedal] == null)
                {
                    return;
                }
                bool[] effects = profile.Effects[pedal];
                if (effects.Length > 0) _plugin.Settings.ABS_enable_flag[pedal] = _plugin.BoolToInt(effects[0]);
                if (effects.Length > 1) _plugin.Settings.RPM_enable_flag[pedal] = _plugin.BoolToInt(effects[1]);
                if (pedal == 1 && effects.Length > 3) _plugin.Settings.G_force_enable_flag[pedal] = _plugin.BoolToInt(effects[3]);
                if (effects.Length > 4) _plugin.Settings.WS_enable_flag[pedal] = _plugin.BoolToInt(effects[4]);
                if (effects.Length > 5) _plugin.Settings.Road_impact_enable_flag[pedal] = _plugin.BoolToInt(effects[5]);
                if (effects.Length > 6) _plugin.Settings.CV1_enable_flag[pedal] = effects[6];
                if (effects.Length > 7) _plugin.Settings.CV2_enable_flag[pedal] = effects[7];
                if (effects.Length > 8) _plugin.Settings.CV3_enable_flag[pedal] = effects[8];
                if (effects.Length > 9) _plugin.Settings.CV4_enable_flag[pedal] = effects[9];
            }

            private void ApplyProfileScripts(DAP_system_profile_cls profile, int pedal)
            {
                if (profile == null || _plugin.EffectPipelines == null) return;
                bool hasBindings = profile.HasScriptBindings || (profile.ScriptBindings != null && profile.ScriptBindings.Count > 0);
                if (!hasBindings) return;

                var slots = new List<PipelineScriptSlot>();
                if (profile.ScriptBindings != null)
                {
                    foreach (var binding in profile.ScriptBindings)
                    {
                        if (binding == null || binding.Pedal != pedal || string.IsNullOrWhiteSpace(binding.ScriptFile)) continue;
                        EffectPreset preset = EffectPresetFiles.FindByFileName(binding.ScriptFile);
                        if (preset == null)
                        {
                            SimHub.Logging.Current.Warn($"Profile script file not found: {binding.ScriptFile}");
                            continue;
                        }
                        var slot = preset.CreateSlot(pedal);
                        slot.Enabled = binding.Enabled;
                        slot.Gain = Math.Max(0.0, Math.Min(10.0, binding.Gain));
                        slots.Add(slot);
                    }
                }
                _plugin.EffectPipelines.ReplacePedalSlots(pedal, slots);
            }

            private void RefreshScriptsUi()
            {
                if (_plugin.wpfHandle?.ScriptEffects_Panel == null) return;
                _plugin.wpfHandle.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _plugin.wpfHandle.ScriptEffects_Panel.RefreshFromExternal();
                }));
            }

            private void UpdateProfileUi(ProfileListItem item)
            {
                if (item == null || _plugin.wpfHandle == null) return;
                _plugin.wpfHandle.Dispatcher.BeginInvoke(new Action(() =>
                {
                    _plugin.wpfHandle.SystemProfile_TabNew.ApplyProfileOnUiWithPath(item.FullPath);
                    _plugin.wpfHandle.updateTheGuiFromConfig();
                }));
            }
            public void RefreshProfileList()
            {

                try
                {

                    if (ProfileList == null) ProfileList = new ObservableCollection<ProfileListItem> { };
                    //if (ProfileList.Count > 0) { ProfileList.Clear(); }


                    if (string.IsNullOrEmpty(_plugin.profileFolderPath) || !Directory.Exists(_plugin.profileFolderPath))
                    {
                        return;
                    }

                    try
                    {

                        string[] fullPaths = Directory.GetFiles(_plugin.profileFolderPath, "*.json");
                        var itemsToRemove = ProfileList
                            .Where(item => !fullPaths.Any(path => Path.GetFileName(path) == item.FileName))
                            .ToList();

                        foreach (var item in itemsToRemove)
                        {
                            ProfileList.Remove(item);
                        }

                        foreach (var path in fullPaths)
                        {
                            string fileName = Path.GetFileName(path);
                            if (!ProfileList.Any(item => item.FileName == fileName))
                            {
                                ProfileListItem item = new ProfileListItem();
                                item.FileName = fileName;
                                item.ListName = Path.GetFileNameWithoutExtension(path);
                                item.ListNameOrig = item.ListName;
                                item.FullPath = Path.GetFullPath(path);
                                item.IsDefault = false;
                                item.IsCurrent = false;

                                ProfileList.Add(item);
                            }
                        }
                        RebuildLookupDictionary();
                        UpdateProfileLabelDefaultAndEditing();
                    }
                    catch (Exception)
                    {

                    }

                }
                catch (Exception)
                {
                }
            }
            public void UpdateProfileLabelDefaultAndEditing()
            {
                if (ProfileList.Count > 0)
                {
                    //reset all config listname
                    foreach (ProfileListItem item in this.ProfileList)
                    {
                        item.ListName = item.ListNameOrig;
                    }
                    var foundItem = this.ProfileList.FirstOrDefault(item => item.FileName == _plugin._calculations.ProfileEditing);
                    if (foundItem != null) foundItem.ListName += "(Active)";
                }

            }
            public static void SaveProfileToJsonFile(DAP_system_profile_cls profileData, string filePath)
            {
                if (profileData == null)
                {
                    SimHub.Logging.Current.Error("Profile is null, cancel action");
                    return;
                }

                try
                {
                    string jsonString = JsonConvert.SerializeObject(profileData, Formatting.Indented);
                    File.WriteAllText(filePath, jsonString, Encoding.UTF8);

                    SimHub.Logging.Current.Info($"Profile svaed: {filePath}");
                }
                catch (Exception ex)
                {
                    SimHub.Logging.Current.Error($"Profile save error: {ex.Message}");
                    throw;
                }
            }

            public void ClearAutoSwitchStatus()
            {
                _lastMatchedKey = string.Empty;
                CurrentGameProfile = string.Empty;
            }
        }
    }
}
