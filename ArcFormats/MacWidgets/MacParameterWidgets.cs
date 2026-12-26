// GARbro-macOS - Native GUI/CLI Parameter Form Providers replacing 43 WPF XAML widgets
// Licensed under GPL-2.0-only (see LICENSE in repository root).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using GameRes.Formats.AZSys;
using GameRes.Formats.CatSystem;
using GameRes.Formats.Cyberworks;
using GameRes.Formats.Dac;
using GameRes.Formats.DxLib;
using GameRes.Formats.Eagls;
using GameRes.Formats.Entis;
using GameRes.Formats.FC01;
using GameRes.Formats.Ikura;
using GameRes.Formats.KiriKiri;
using GameRes.Formats.Lucifen;
using GameRes.Formats.Majiro;
using GameRes.Formats.Marble;
using GameRes.Formats.Mg;
using GameRes.Formats.Musica;
using GameRes.Formats.NScripter;
using GameRes.Formats.NSystem;
using GameRes.Formats.NitroPlus;
using GameRes.Formats.NonColor;
using GameRes.Formats.Properties;
using GameRes.Formats.Qlie;
using GameRes.Formats.RealLive;
using GameRes.Formats.Selene;
using GameRes.Formats.ShiinaRio;
using GameRes.Formats.Strings;
using GameRes.Formats.Tactics;
using GameRes.Formats.YuRis;
using GameRes.MacCompat.Parameters;

namespace GameRes.Formats.GUI
{
    internal static class WidgetHelpers
    {
        public static List<ParameterOption> ToOptions(IEnumerable<string> items)
        {
            var list = new List<ParameterOption>();
            if (items == null) return list;
            foreach (var s in items)
                list.Add(new ParameterOption { Value = s ?? "", Label = s ?? "" });
            return list;
        }

        public static List<ParameterOption> ToOptions(IEnumerable<KeyValuePair<string, string>> items)
        {
            var list = new List<ParameterOption>();
            if (items == null) return list;
            foreach (var kv in items)
                list.Add(new ParameterOption { Value = kv.Value ?? "", Label = kv.Key ?? "", Detail = kv.Value });
            return list;
        }

        public static string GetOrDefault(IReadOnlyDictionary<string, string> values, string key, string fallback)
        {
            return values != null && values.TryGetValue(key, out var v) && v != null ? v : fallback;
        }

        public static bool GetBool(IReadOnlyDictionary<string, string> values, string key, bool fallback)
        {
            if (values != null && values.TryGetValue(key, out var v) && bool.TryParse(v, out var b))
                return b;
            return fallback;
        }

        public static uint GetHexUInt32(IReadOnlyDictionary<string, string> values, string key, uint fallback)
        {
            if (values != null && values.TryGetValue(key, out var v))
            {
                v = v?.Trim();
                if (!string.IsNullOrEmpty(v))
                {
                    if (v.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                        v = v.Substring(2);
                    if (uint.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
                        return parsed;
                }
            }
            return fallback;
        }
    }

    public abstract class SimpleSchemeWidget : IParameterFormProvider
    {
        protected readonly List<ParameterOption> m_options;
        protected readonly string m_fieldLabel;
        protected readonly Func<string> m_getter;
        protected readonly Action<string> m_setter;

        public ParamCombo Scheme { get; } = new ParamCombo();
        public ParamCombo Title => Scheme;
        public ParamCombo ScriptScheme => Scheme;

        protected SimpleSchemeWidget(IEnumerable<string> options, string fieldLabel, Func<string> getter, Action<string> setter, bool selectLastByDefault = false)
        {
            m_options = WidgetHelpers.ToOptions(options);
            m_fieldLabel = fieldLabel;
            m_getter = getter;
            m_setter = setter;
            string cur = getter();
            if (string.IsNullOrEmpty(cur) && m_options.Count > 0)
                cur = selectLastByDefault ? m_options[m_options.Count - 1].Value : m_options[0].Value;
            Scheme.SelectedValue = cur;
            Scheme.SelectedItem = cur;
        }

        public virtual ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            string cur = m_getter();
            if (string.IsNullOrEmpty(cur) && m_options.Count > 0)
                cur = m_options[0].Value;
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = $"{formatTag} Encryption / Scheme",
                Notice = notice,
                IsCreation = isCreation,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "scheme",
                        Label = m_fieldLabel,
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = cur,
                        Options = m_options,
                    }
                }
            };
        }

        public virtual void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            string val = WidgetHelpers.GetOrDefault(values, "scheme",
                         WidgetHelpers.GetOrDefault(values, "title", m_getter()));
            Scheme.SelectedValue = val;
            Scheme.SelectedItem = val;
            m_setter(val ?? "");
        }
    }

    public abstract class TitlePasswordWidget : IParameterFormProvider
    {
        protected readonly List<ParameterOption> m_titleOptions;
        protected readonly string m_passwordFieldKey;
        protected readonly string m_passwordLabel;
        protected readonly Func<string> m_getPassword;
        protected readonly Action<string> m_setPassword;
        protected readonly Func<string> m_getTitle;
        protected readonly Action<string> m_setTitle;

        public ParamCombo Title { get; } = new ParamCombo();
        public ParamText Password { get; } = new ParamText();
        public ParamText Key => Password;
        public ParamText PassPhrase => Password;
        public ParamText Passphrase => Password;

        protected TitlePasswordWidget(
            IEnumerable<KeyValuePair<string, string>> knownPairs,
            string passwordFieldKey,
            string passwordLabel,
            Func<string> getPassword,
            Action<string> setPassword,
            Func<string> getTitle = null,
            Action<string> setTitle = null)
        {
            m_titleOptions = WidgetHelpers.ToOptions(knownPairs);
            m_passwordFieldKey = passwordFieldKey;
            m_passwordLabel = passwordLabel;
            m_getPassword = getPassword;
            m_setPassword = setPassword;
            m_getTitle = getTitle;
            m_setTitle = setTitle;
            Password.Text = getPassword() ?? "";
        }

        public virtual ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            string curPass = m_getPassword() ?? "";
            string curTitle = m_getTitle?.Invoke() ?? "";
            if (string.IsNullOrEmpty(curTitle) && !string.IsNullOrEmpty(curPass))
                curTitle = m_titleOptions.FirstOrDefault(o => o.Value == curPass)?.Value ?? "";

            var fields = new List<ParameterField>();
            if (m_titleOptions.Count > 0)
            {
                fields.Add(new ParameterField
                {
                    Key = "title",
                    Label = "Game / Preset",
                    Kind = ParameterFieldKind.Choice,
                    DefaultValue = curTitle,
                    LinkedTargetKey = m_passwordFieldKey,
                    Options = m_titleOptions,
                });
            }
            fields.Add(new ParameterField
            {
                Key = m_passwordFieldKey,
                Label = m_passwordLabel,
                Kind = ParameterFieldKind.Text,
                DefaultValue = curPass,
            });
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = $"{formatTag} Encryption Parameters",
                Notice = notice,
                IsCreation = isCreation,
                Fields = fields,
            };
        }

        public virtual void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            string pass = WidgetHelpers.GetOrDefault(values, m_passwordFieldKey, null);
            string title = WidgetHelpers.GetOrDefault(values, "title", null);
            if (string.IsNullOrEmpty(pass) && !string.IsNullOrEmpty(title))
            {
                var match = m_titleOptions.FirstOrDefault(o =>
                    string.Equals(o.Label, title, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(o.Value, title, StringComparison.OrdinalIgnoreCase));
                pass = match != null ? match.Value : title;
            }
            pass ??= m_getPassword() ?? "";
            Password.Text = pass;
            m_setPassword(pass);
            if (m_setTitle != null && title != null)
                m_setTitle(title);
        }
    }

    // -------------------------------------------------------------------------
    // 1. Access / Decryption Widgets
    // -------------------------------------------------------------------------

    public class WidgetAZ : SimpleSchemeWidget
    {
        public WidgetAZ() : base(
            AZSys.ArcOpener.KnownKeys.Keys.OrderBy(x => x),
            "Script Scheme",
            () => Settings.Default.AZScriptScheme,
            v => Settings.Default.AZScriptScheme = v) { }
    }

    public class WidgetAGS : SimpleSchemeWidget
    {
        public WidgetAGS(IEnumerable<string> known_titles) : base(
            new[] { arcStrings.ArcNoEncryption }.Concat(known_titles.OrderBy(x => x)),
            "Game Title",
            () => Settings.Default.AGSTitle,
            v => Settings.Default.AGSTitle = v) { }
    }

    public class WidgetBELL : SimpleSchemeWidget
    {
        public WidgetBELL() : base(
            new[] { arcStrings.ArcIgnoreEncryption }.Concat(Cyberworks.DatOpener.KnownSchemes.Keys.OrderBy(x => x)),
            "Game Title",
            () => Settings.Default.BELLTitle,
            v => Settings.Default.BELLTitle = v) { }
    }

    public class WidgetBELLDATA : SimpleSchemeWidget
    {
        public WidgetBELLDATA() : base(
            new[] { arcStrings.ArcIgnoreEncryption }.Concat(Cyberworks.DataOpener.KnownSchemes.Keys.OrderBy(x => x)),
            "Game Title",
            () => Settings.Default.BELLDATATitle,
            v => Settings.Default.BELLDATATitle = v) { }
    }

    public class WidgetSCENE : SimpleSchemeWidget
    {
        public WidgetSCENE() : base(
            new[] { arcStrings.YPFTryGuess }.Concat(RealLive.SceneOpener.KnownKeys.Keys.OrderBy(x => x)),
            "SiglusEngine Game Title",
            () => Settings.Default.SCENETitle,
            v => Settings.Default.SCENETitle = v) { }
    }

    public class WidgetDXA : IParameterFormProvider
    {
        readonly Dictionary<string, IDxKey> m_knownKeys;
        public byte[] PresetBytes { get; private set; }
        public string ManualPassword { get; private set; } = "";

        public WidgetDXA(IDictionary<string, IDxKey> titles)
        {
            m_knownKeys = titles != null
                ? new Dictionary<string, IDxKey>(titles, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, IDxKey>(StringComparer.OrdinalIgnoreCase);
        }

        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            var fields = new List<ParameterField>();
            if (m_knownKeys.Count > 0)
            {
                var options = WidgetHelpers.ToOptions(m_knownKeys.Keys.OrderBy(x => x));
                options.Insert(0, new ParameterOption { Value = "", Label = "Enter password manually" });
                fields.Add(new ParameterField
                {
                    Key = "title",
                    Label = "Game / Preset",
                    Kind = ParameterFieldKind.Choice,
                    DefaultValue = "",
                    Options = options,
                });
            }
            fields.Add(new ParameterField
            {
                Key = "password",
                Label = "DXA8 Password",
                Kind = ParameterFieldKind.Password,
                DefaultValue = "",
                EnabledWhenEmptyKey = m_knownKeys.Count > 0 ? "title" : null,
            });
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = $"{formatTag} Encryption Parameters",
                Notice = notice,
                IsCreation = isCreation,
                Fields = fields,
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            string title = WidgetHelpers.GetOrDefault(values, "title",
                           WidgetHelpers.GetOrDefault(values, "scheme", ""));
            string password = WidgetHelpers.GetOrDefault(values, "password", "");
            if (string.IsNullOrEmpty(title))
            {
                PresetBytes = null;
                ManualPassword = password;
                return;
            }
            if (!string.IsNullOrEmpty(password))
                throw new ArgumentException("Choose a DXA8 preset or enter a password, not both.");
            if (!m_knownKeys.TryGetValue(title, out var preset) || preset?.Password == null)
                throw new ArgumentException("Unknown DXA8 preset.");
            PresetBytes = preset.Password;
            ManualPassword = null;
        }
    }

    public class WidgetSCR : SimpleSchemeWidget
    {
        public WidgetSCR() : base(
            new[] { arcStrings.ArcIgnoreEncryption }.Concat(MedOpener.KnownSchemes.Keys.OrderBy(x => x)),
            "Script Encryption Scheme",
            () => Settings.Default.MEDScriptScheme,
            v => Settings.Default.MEDScriptScheme = v) { }
    }

    public class WidgetEAGLS : SimpleSchemeWidget
    {
        public WidgetEAGLS() : base(
            new[] { arcStrings.ArcIgnoreEncryption }.Concat(Eagls.PakOpener.KnownSchemes.Keys),
            "Encryption Scheme",
            () => Settings.Default.EAGLSEncryption,
            v => Settings.Default.EAGLSEncryption = v) { }
    }

    public class WidgetNOA : SimpleSchemeWidget
    {
        public WidgetNOA() : base(
            new[] { arcStrings.ArcIgnoreEncryption }.Concat(NoaOpener.KnownKeys.Keys.OrderBy(x => x)),
            "Game / Key Scheme",
            () => Settings.Default.NOAScheme,
            v => Settings.Default.NOAScheme = v) { }
    }

    public class WidgetGYU : SimpleSchemeWidget
    {
        public WidgetGYU(IEnumerable<string> titles) : base(
            titles,
            "Game Title",
            () => Settings.Default.GYUTitle,
            v => Settings.Default.GYUTitle = v) { }
    }

    public class WidgetISF : SimpleSchemeWidget
    {
        public WidgetISF() : base(
            new[] { arcStrings.ArcIgnoreEncryption }.Concat(MpxOpener.KnownSecrets.Keys.OrderBy(x => x)),
            "Secret Scheme",
            () => Settings.Default.ISFScheme,
            v => Settings.Default.ISFScheme = v) { }
    }

    public class WidgetXP3 : SimpleSchemeWidget
    {
        public WidgetXP3() : base(
            new[] { arcStrings.ArcNoEncryption }.Concat(Xp3Opener.KnownSchemes.Keys.OrderBy(x => x)),
            "KiriKiri XP3 Encryption Scheme",
            () => Settings.Default.XP3Scheme,
            v => Settings.Default.XP3Scheme = v) { }

        public ICrypt GetScheme() => Xp3Opener.GetScheme(Scheme.SelectedValue as string);
    }

    public class WidgetLEAF : SimpleSchemeWidget
    {
        public WidgetLEAF(IEnumerable<string> titles) : base(
            titles.OrderBy(x => x),
            "Game Title",
            () => Settings.Default.LEAFTitle,
            v => Settings.Default.LEAFTitle = v) { }
    }

    public class WidgetLPK : SimpleSchemeWidget
    {
        public WidgetLPK() : base(
            LpkOpener.KnownSchemes.Keys.OrderBy(x => x),
            "Lucifen Encryption Scheme",
            () => Settings.Default.LPKScheme,
            v => Settings.Default.LPKScheme = v) { }
    }

    public class WidgetMGPK : SimpleSchemeWidget
    {
        public WidgetMGPK() : base(
            new[] { arcStrings.ArcNoEncryption }.Concat(MgpkOpener.KnownKeys.Keys.OrderBy(x => x)),
            "Game Title",
            () => Settings.Default.MGPKTitle,
            v => Settings.Default.MGPKTitle = v) { }
    }

    public class WidgetPAZ : SimpleSchemeWidget
    {
        public WidgetPAZ(PazOpener paz) : base(
            paz.KnownTitles.Keys.OrderBy(x => x),
            "Game Title",
            () => Settings.Default.PAZTitle,
            v => Settings.Default.PAZTitle = v) { }
    }

    public class WidgetNPA : SimpleSchemeWidget
    {
        public WidgetNPA() : base(
            new[] { arcStrings.ArcNoEncryption }.Concat(NpaOpener.KnownSchemes.Keys.OrderBy(x => x)),
            "NitroPlus NPA Scheme",
            () => Settings.Default.NPAScheme,
            v => Settings.Default.NPAScheme = v) { }
    }

    public class WidgetNPK : SimpleSchemeWidget
    {
        public WidgetNPK(IEnumerable<string> titles) : base(
            titles.OrderBy(x => x),
            "NitroPlus NPK Scheme",
            () => Settings.Default.NPKScheme,
            v => Settings.Default.NPKScheme = v) { }
    }

    public class WidgetNCARC : SimpleSchemeWidget
    {
        public WidgetNCARC() : base(
            NonColor.DatOpener.KnownSchemes.Keys.OrderBy(x => x),
            "NonColor Scheme",
            () => Settings.Default.NCARCScheme,
            v => Settings.Default.NCARCScheme = v) { }
    }

    public class WidgetQLIE : SimpleSchemeWidget
    {
        public WidgetQLIE() : base(
            new[] { arcStrings.QLIEDefaultScheme }.Concat(Qlie.PackOpener.KnownKeys.Keys.OrderBy(x => x)),
            "QLIE Game Key",
            () => Settings.Default.QLIEScheme,
            v => Settings.Default.QLIEScheme = v) { }
    }

    public class WidgetWARC : SimpleSchemeWidget
    {
        public WidgetWARC() : base(
            ShiinaRio.Decoder.KnownSchemes.Select(s => s.Name),
            "ShiinaRio WARC Scheme",
            () => Settings.Default.WARCScheme,
            v => Settings.Default.WARCScheme = v,
            selectLastByDefault: true) { }
    }

    public class WidgetSJDAT : SimpleSchemeWidget
    {
        public WidgetSJDAT(IEnumerable<string> known_schemes) : base(
            known_schemes.OrderBy(x => x),
            "Game Title",
            () => Settings.Default.SJDatTitle,
            v => Settings.Default.SJDatTitle = v) { }
    }

    public class WidgetTactics : SimpleSchemeWidget
    {
        public WidgetTactics() : base(
            Arc2Opener.KnownSchemes.Keys.OrderBy(x => x),
            "Tactics Game Title",
            () => Settings.Default.TacticsArcTitle,
            v => Settings.Default.TacticsArcTitle = v) { }
    }

    public class WidgetPCK : SimpleSchemeWidget
    {
        public WidgetPCK(IEnumerable<string> keys) : base(
            keys,
            "Game Title",
            () => Settings.Default.PCKTitle,
            v => Settings.Default.PCKTitle = v) { }
    }

    public class WidgetYPF : SimpleSchemeWidget
    {
        public WidgetYPF() : base(
            new[] { arcStrings.ArcDefault }.Concat(YpfOpener.KnownSchemes.Keys.OrderBy(x => x)),
            "YU-RIS YPF Scheme",
            () => Settings.Default.YPFScheme,
            v => Settings.Default.YPFScheme = v) { }
    }

    public class WidgetGAL : TitlePasswordWidget
    {
        public WidgetGAL(IDictionary<string, string> known_keys) : base(
            new[] { new KeyValuePair<string, string>(arcStrings.ArcIgnoreEncryption, "") }
                .Concat(known_keys.OrderBy(x => x.Key)),
            "key",
            "LiveMaker GAL Key (4+ chars)",
            () => Settings.Default.GALKey,
            v => Settings.Default.GALKey = v) { }
    }

    public class WidgetRCT : TitlePasswordWidget
    {
        public WidgetRCT() : base(
            RctFormat.KnownKeys.OrderBy(x => x.Key),
            "password",
            "Majiro RCT Password",
            () => Settings.Default.RCTPassword,
            v => Settings.Default.RCTPassword = v,
            () => Settings.Default.RCTTitle,
            v => Settings.Default.RCTTitle = v) { }
    }

    public class WidgetMBL : TitlePasswordWidget
    {
        public WidgetMBL() : base(
            new[] { new KeyValuePair<string, string>(arcStrings.ArcDefault, "") }
                .Concat(MblOpener.KnownKeys),
            "passphrase",
            "Marble MBL Passphrase",
            () => Settings.Default.MBLPassPhrase,
            v => Settings.Default.MBLPassPhrase = v) { }
    }

    public class WidgetNSA : TitlePasswordWidget
    {
        public WidgetNSA(IDictionary<string, string> known_keys) : base(
            known_keys.OrderBy(x => x.Key),
            "password",
            "NScripter / NS2 Password",
            () => Settings.Default.NSAPassword,
            v => Settings.Default.NSAPassword = v,
            () => Settings.Default.NSATitle,
            v => Settings.Default.NSATitle = v) { }
    }

    public class WidgetMSD : TitlePasswordWidget
    {
        public WidgetMSD() : base(
            new[] { new KeyValuePair<string, string>(arcStrings.ArcNoEncryption, "") }
                .Concat(FjsysOpener.KnownPasswords.OrderBy(x => x.Key)),
            "password",
            "FJSYS / MSD Password",
            () => Settings.Default.FJSYSPassword,
            v => Settings.Default.FJSYSPassword = v) { }
    }

    public class WidgetZIP : TitlePasswordWidget
    {
        public WidgetZIP(IEnumerable titles) : base(
            ConvertZipTitles(titles),
            "password",
            "ZIP Password",
            () => Settings.Default.ZIPPassword,
            v => Settings.Default.ZIPPassword = v) { }

        private static IEnumerable<KeyValuePair<string, string>> ConvertZipTitles(IEnumerable titles)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (titles is IDictionary<string, string> dict)
                return dict.OrderBy(x => x.Key);
            if (titles != null)
            {
                foreach (var item in titles)
                {
                    if (item is KeyValuePair<string, string> kv)
                        list.Add(kv);
                }
            }
            return list.OrderBy(x => x.Key);
        }
    }

    public class WidgetKCAP : TitlePasswordWidget
    {
        public WidgetKCAP() : base(
            new[] { new KeyValuePair<string, string>(arcStrings.ArcDefault, Selene.PackOpener.GetPassPhrase(null) ?? "") }
                .Concat(Selene.PackOpener.KnownSchemes.OrderBy(x => x.Key)),
            "passphrase",
            "Selene KCAP Passphrase",
            () => Settings.Default.KCAPPassPhrase,
            v => Settings.Default.KCAPPassPhrase = v,
            () => Settings.Default.KCAPScheme,
            v => Settings.Default.KCAPScheme = v) { }
    }

    public class WidgetMCG : IParameterFormProvider
    {
        public ParamText Passkey { get; } = new ParamText();

        public WidgetMCG()
        {
            Passkey.Text = Settings.Default.MCGLastKey.ToString("X2", CultureInfo.InvariantCulture);
        }

        public byte GetKey()
        {
            return byte.TryParse(Passkey.Text?.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte k) ? k : (byte)0;
        }

        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            var options = new List<ParameterOption>
            {
                new ParameterOption { Value = "00", Label = arcStrings.ArcIgnoreEncryption }
            };
            foreach (var kv in McgFormat.KnownKeys.OrderBy(x => x.Key))
                options.Add(new ParameterOption { Value = kv.Value.ToString("X2"), Label = kv.Key, Detail = $"0x{kv.Value:X2}" });

            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "FC01 MCG / MCA Key",
                Notice = notice,
                IsCreation = isCreation,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "title",
                        Label = "Game Preset",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = Passkey.Text,
                        LinkedTargetKey = "passkey",
                        Options = options,
                    },
                    new ParameterField
                    {
                        Key = "passkey",
                        Label = "Hex Byte Key (00-FF)",
                        Kind = ParameterFieldKind.Text,
                        DefaultValue = Passkey.Text,
                    }
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            string hex = WidgetHelpers.GetOrDefault(values, "passkey",
                         WidgetHelpers.GetOrDefault(values, "title", Passkey.Text));
            Passkey.Text = hex;
            Settings.Default.MCGLastKey = GetKey();
        }
    }

    public class WidgetDPK : IParameterFormProvider
    {
        public ParamText Key1 { get; } = new ParamText();
        public ParamText Key2 { get; } = new ParamText();

        public WidgetDPK()
        {
            Key1.Text = Settings.Default.DPKKey1.ToString("X", CultureInfo.InvariantCulture);
            Key2.Text = Settings.Default.DPKKey2.ToString("X8", CultureInfo.InvariantCulture);
        }

        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            var options = new List<ParameterOption>();
            if (DpkOpener.KnownSchemes != null)
            {
                foreach (var s in DpkOpener.KnownSchemes)
                    options.Add(new ParameterOption { Value = s.Name, Label = s.Name, Detail = $"{s.Key1:X} / {s.Key2:X8}" });
            }
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "DAC DPK Encryption",
                Notice = notice,
                IsCreation = isCreation,
                Fields = new List<ParameterField>
                {
                    new ParameterField { Key = "scheme", Label = "Game Scheme", Kind = ParameterFieldKind.Choice, DefaultValue = Settings.Default.DPKLastScheme, Options = options },
                    new ParameterField { Key = "key1", Label = "Key 1 (Hex)", Kind = ParameterFieldKind.Text, DefaultValue = Key1.Text },
                    new ParameterField { Key = "key2", Label = "Key 2 (Hex)", Kind = ParameterFieldKind.Text, DefaultValue = Key2.Text },
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            string schemeName = WidgetHelpers.GetOrDefault(values, "scheme", null);
            if (!string.IsNullOrEmpty(schemeName) && DpkOpener.KnownSchemes != null)
            {
                var matched = DpkOpener.KnownSchemes.FirstOrDefault(s => string.Equals(s.Name, schemeName, StringComparison.OrdinalIgnoreCase));
                if (matched != null)
                {
                    Settings.Default.DPKLastScheme = matched.Name;
                    Key1.Text = matched.Key1.ToString("X", CultureInfo.InvariantCulture);
                    Key2.Text = matched.Key2.ToString("X8", CultureInfo.InvariantCulture);
                }
            }
            if (values != null && values.TryGetValue("key1", out var k1) && !string.IsNullOrWhiteSpace(k1))
                Key1.Text = k1.Trim();
            if (values != null && values.TryGetValue("key2", out var k2) && !string.IsNullOrWhiteSpace(k2))
                Key2.Text = k2.Trim();
        }
    }

    public class WidgetINT : IParameterFormProvider
    {
        public IntEncryptionInfo Info { get; private set; }

        public WidgetINT()
        {
            var existing = Settings.Default.INTEncryption;
            Info = existing != null
                ? new IntEncryptionInfo { Scheme = existing.Scheme, Password = existing.Password, Key = existing.Key }
                : new IntEncryptionInfo();
        }

        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            var options = new List<ParameterOption>();
            foreach (var kv in IntOpener.KnownSchemes.OrderBy(x => x.Key))
                options.Add(new ParameterOption { Value = kv.Key, Label = kv.Key, Detail = kv.Value.Passphrase });

            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "CatSystem2 INT Encryption",
                Notice = notice ?? arcStrings.INTNotice,
                IsCreation = isCreation,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "scheme",
                        Label = "Known Game Scheme",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = Info.Scheme ?? "",
                        Options = options,
                    },
                    new ParameterField
                    {
                        Key = "exePath",
                        Label = "Detect from Game Executable (.exe/.bin)",
                        Description = "Optional: select the Windows game .exe to extract the CatSystem2 passkey directly on macOS.",
                        Kind = ParameterFieldKind.FilePath,
                        FileFilter = "exe,bin",
                        DefaultValue = "",
                    },
                    new ParameterField
                    {
                        Key = "passphrase",
                        Label = "Passphrase",
                        Kind = ParameterFieldKind.Text,
                        DefaultValue = Info.Password ?? "",
                    },
                    new ParameterField
                    {
                        Key = "passkey",
                        Label = "Hex Passkey (8-digit hex)",
                        Kind = ParameterFieldKind.Text,
                        DefaultValue = Info.Key.HasValue ? Info.Key.Value.ToString("X8", CultureInfo.InvariantCulture) : "",
                    },
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            if (values == null) return;

            string exePath = WidgetHelpers.GetOrDefault(values, "exePath", "");
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                var passFromExe = IntOpener.GetPassFromExe(exePath);
                if (!string.IsNullOrEmpty(passFromExe))
                {
                    Info.Password = passFromExe;
                    Info.Key = KeyData.EncodePassPhrase(passFromExe);
                    Settings.Default.INTEncryption = Info;
                    return;
                }
            }

            string scheme = WidgetHelpers.GetOrDefault(values, "scheme", "");
            if (!string.IsNullOrEmpty(scheme) && IntOpener.KnownSchemes.TryGetValue(scheme, out var keyData))
            {
                Info.Scheme = scheme;
                Info.Password = keyData.Passphrase;
                Info.Key = keyData.Key;
            }

            string passphrase = WidgetHelpers.GetOrDefault(values, "passphrase", null);
            if (!string.IsNullOrEmpty(passphrase) && passphrase != Info.Password)
            {
                Info.Password = passphrase;
                Info.Key = KeyData.EncodePassPhrase(passphrase);
            }

            string passkeyHex = WidgetHelpers.GetOrDefault(values, "passkey", null);
            if (!string.IsNullOrWhiteSpace(passkeyHex) &&
                uint.TryParse(passkeyHex.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint parsedKey))
            {
                Info.Key = parsedKey;
            }

            Settings.Default.INTEncryption = Info;
        }
    }

    // -------------------------------------------------------------------------
    // 2. Archive Creation / Repacking Widgets
    // -------------------------------------------------------------------------

    public class CreateXP3Widget : IParameterFormProvider
    {
        static string DefaultScheme()
        {
            string selected = Settings.Default.XP3Scheme;
            return !string.IsNullOrEmpty(selected) && Xp3Opener.KnownSchemes.TryGetValue(selected, out var scheme)
                && Xp3Opener.CanWriteScheme(scheme) ? selected : arcStrings.ArcNoEncryption;
        }

        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            var schemes = new[] { arcStrings.ArcNoEncryption }.Concat(Xp3Opener.KnownSchemes
                .Where(pair => Xp3Opener.CanWriteScheme(pair.Value)).Select(pair => pair.Key).OrderBy(x => x));
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create KiriKiri XP3 Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "version",
                        Label = "XP3 Version",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = Settings.Default.XP3Version.ToString(CultureInfo.InvariantCulture),
                        Options = new List<ParameterOption>
                        {
                            new ParameterOption { Value = "1", Label = "Version 1" },
                            new ParameterOption { Value = "2", Label = "Version 2" },
                            new ParameterOption { Value = "3", Label = "Version 3 (hnfn)" },
                        }
                    },
                    new ParameterField
                    {
                        Key = "scheme",
                        Label = "Encryption Scheme",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = DefaultScheme(),
                        Options = WidgetHelpers.ToOptions(schemes),
                    },
                    new ParameterField { Key = "compressHeader", Label = "Compress Archive Index", Kind = ParameterFieldKind.Boolean, DefaultValue = Settings.Default.XP3CompressHeader.ToString() },
                    new ParameterField { Key = "compressContents", Label = "Compress File Contents", Kind = ParameterFieldKind.Boolean, DefaultValue = Settings.Default.XP3CompressContents.ToString() },
                    new ParameterField { Key = "retainStructure", Label = "Retain Folder Structure", Kind = ParameterFieldKind.Boolean, DefaultValue = Settings.Default.XP3RetainStructure.ToString() },
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            string selected = WidgetHelpers.GetOrDefault(values, "scheme", DefaultScheme());
            // CLI scripts use the English option even when the GUI is localized.
            if (string.Equals(selected, "no encryption", StringComparison.OrdinalIgnoreCase))
                selected = arcStrings.ArcNoEncryption;
            if (!string.IsNullOrEmpty(selected) && selected != arcStrings.ArcNoEncryption)
            {
                if (!Xp3Opener.KnownSchemes.TryGetValue(selected, out var scheme))
                    throw new ArgumentException($"Unknown XP3 scheme: {selected}");
                if (!Xp3Opener.CanWriteScheme(scheme))
                    throw new NotSupportedException($"XP3 scheme is read-only: {selected}");
            }
            if (int.TryParse(WidgetHelpers.GetOrDefault(values, "version", ""), out int ver) && (ver == 1 || ver == 2 || ver == 3))
                Settings.Default.XP3Version = ver;
            Settings.Default.XP3Scheme = selected;
            Settings.Default.XP3CompressHeader = WidgetHelpers.GetBool(values, "compressHeader", Settings.Default.XP3CompressHeader);
            Settings.Default.XP3CompressContents = WidgetHelpers.GetBool(values, "compressContents", Settings.Default.XP3CompressContents);
            Settings.Default.XP3RetainStructure = WidgetHelpers.GetBool(values, "retainStructure", Settings.Default.XP3RetainStructure);
        }
    }

    public class CreateONSWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create NScripter NSA Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "compression",
                        Label = "Compression Method",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = Settings.Default.ONSCompression.ToString(),
                        Options = new List<ParameterOption>
                        {
                            new ParameterOption { Value = "None", Label = "None (Uncompressed)" },
                            new ParameterOption { Value = "SPB", Label = "SPB" },
                            new ParameterOption { Value = "LZSS", Label = "LZSS" },
                            new ParameterOption { Value = "NBZ", Label = "NBZ (BZip2)" },
                        }
                    }
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            string val = WidgetHelpers.GetOrDefault(values, "compression", "");
            if (Enum.TryParse<NScripter.Compression>(val, ignoreCase: true, out var comp))
                Settings.Default.ONSCompression = comp;
        }
    }

    public class CreateRPAWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create Ren'Py RPA Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "key",
                        Label = "Obfuscation Key (Hex)",
                        Kind = ParameterFieldKind.Text,
                        DefaultValue = Settings.Default.RPAKey.ToString("x", CultureInfo.InvariantCulture),
                    }
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            Settings.Default.RPAKey = WidgetHelpers.GetHexUInt32(values, "key", Settings.Default.RPAKey);
        }
    }

    public class CreateNPAWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            var schemes = new[] { arcStrings.ArcNoEncryption }.Concat(NpaOpener.KnownSchemes.Keys.OrderBy(x => x));
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create NitroPlus NPA Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "scheme",
                        Label = "Encryption Scheme",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = Settings.Default.NPAScheme ?? arcStrings.ArcNoEncryption,
                        Options = WidgetHelpers.ToOptions(schemes),
                    },
                    new ParameterField { Key = "key1", Label = "Key 1 (Hex)", Kind = ParameterFieldKind.Text, DefaultValue = Settings.Default.NPAKey1.ToString("X8") },
                    new ParameterField { Key = "key2", Label = "Key 2 (Hex)", Kind = ParameterFieldKind.Text, DefaultValue = Settings.Default.NPAKey2.ToString("X8") },
                    new ParameterField { Key = "compressContents", Label = "Compress Contents", Kind = ParameterFieldKind.Boolean, DefaultValue = Settings.Default.NPACompressContents.ToString() },
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            Settings.Default.NPAScheme = WidgetHelpers.GetOrDefault(values, "scheme", Settings.Default.NPAScheme);
            Settings.Default.NPAKey1 = WidgetHelpers.GetHexUInt32(values, "key1", Settings.Default.NPAKey1);
            Settings.Default.NPAKey2 = WidgetHelpers.GetHexUInt32(values, "key2", Settings.Default.NPAKey2);
            Settings.Default.NPACompressContents = WidgetHelpers.GetBool(values, "compressContents", Settings.Default.NPACompressContents);
        }
    }

    public class CreateSGWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create Steins;Gate NPA Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "encoding",
                        Label = "Filename Encoding",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = Settings.Default.SGFileNameEncoding ?? "shift-jis",
                        Options = new List<ParameterOption>
                        {
                            new ParameterOption { Value = "shift-jis", Label = "Shift-JIS (Japan release)" },
                            new ParameterOption { Value = "utf-16", Label = "UTF-16LE (JAST USA release)" },
                            new ParameterOption { Value = "ansi", Label = "ANSI (Windows default)" },
                        }
                    }
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            Settings.Default.SGFileNameEncoding = WidgetHelpers.GetOrDefault(values, "encoding", Settings.Default.SGFileNameEncoding);
        }
    }

    public class CreateAMIWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create Amaterasu AMI Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField { Key = "useBaseArchive", Label = "Use Base Archive", Kind = ParameterFieldKind.Boolean, DefaultValue = Settings.Default.AMIUseBaseArchive.ToString() },
                    new ParameterField { Key = "baseArchive", Label = "Base Archive Path", Kind = ParameterFieldKind.FilePath, DefaultValue = Settings.Default.AMIBaseArchive ?? "" },
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            Settings.Default.AMIUseBaseArchive = WidgetHelpers.GetBool(values, "useBaseArchive", Settings.Default.AMIUseBaseArchive);
            Settings.Default.AMIBaseArchive = WidgetHelpers.GetOrDefault(values, "baseArchive", Settings.Default.AMIBaseArchive);
        }
    }

    public class CreateINTWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create CatSystem2 INT Archive",
                Notice = arcStrings.INTCreationNotice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField { Key = "info", Label = "Note", Kind = ParameterFieldKind.Info, DefaultValue = arcStrings.INTCreationNotice, ReadOnly = true }
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values) { }
    }

    public class CreatePDWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create FlyingShine PD Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField { Key = "scrambleContents", Label = "Scramble Contents", Kind = ParameterFieldKind.Boolean, DefaultValue = Settings.Default.PDScrambleContents.ToString() }
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            Settings.Default.PDScrambleContents = WidgetHelpers.GetBool(values, "scrambleContents", Settings.Default.PDScrambleContents);
        }
    }

    public class CreateARCWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create Will Co. ARC Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField
                    {
                        Key = "nameLength",
                        Label = "Filename Max Length",
                        Kind = ParameterFieldKind.Choice,
                        DefaultValue = Settings.Default.ARCNameLength.ToString(CultureInfo.InvariantCulture),
                        Options = new List<ParameterOption>
                        {
                            new ParameterOption { Value = "8", Label = "8 characters" },
                            new ParameterOption { Value = "12", Label = "12 characters" },
                        }
                    }
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            if (int.TryParse(WidgetHelpers.GetOrDefault(values, "nameLength", ""), out int len) && (len == 8 || len == 12))
                Settings.Default.ARCNameLength = len;
        }
    }

    public class CreateYPFWidget : IParameterFormProvider
    {
        public ParameterFormDescriptor DescribeForm(string formatTag, string notice, bool isCreation)
        {
            return new ParameterFormDescriptor
            {
                FormatTag = formatTag,
                Title = "Create YU-RIS YPF Archive",
                Notice = notice,
                IsCreation = true,
                Fields = new List<ParameterField>
                {
                    new ParameterField { Key = "version", Label = "YPF Version (Hex)", Kind = ParameterFieldKind.Text, DefaultValue = Settings.Default.YPFVersion.ToString("X", CultureInfo.InvariantCulture) },
                    new ParameterField { Key = "key", Label = "XOR Key Byte (Hex, blank = none)", Kind = ParameterFieldKind.Text, DefaultValue = Settings.Default.YPFKey <= 0xFF ? Settings.Default.YPFKey.ToString("X2", CultureInfo.InvariantCulture) : "" },
                }
            };
        }

        public void ApplyValues(IReadOnlyDictionary<string, string> values)
        {
            Settings.Default.YPFVersion = WidgetHelpers.GetHexUInt32(values, "version", Settings.Default.YPFVersion);
            string keyStr = WidgetHelpers.GetOrDefault(values, "key", null);
            if (keyStr != null)
            {
                if (string.IsNullOrWhiteSpace(keyStr))
                    Settings.Default.YPFKey = uint.MaxValue;
                else if (uint.TryParse(keyStr.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint k) && k <= 0xFF)
                    Settings.Default.YPFKey = k;
            }
        }
    }
}

namespace GameRes.Formats.Rpm
{
    using GameRes.Formats.Properties;
    using GameRes.Formats.GUI;

    public class WidgetARC : SimpleSchemeWidget
    {
        public WidgetARC() : base(
            ArcOpener.KnownSchemes.Keys.OrderBy(x => x),
            "RPM Encryption Scheme",
            () => Settings.Default.RPMScheme,
            v => Settings.Default.RPMScheme = v) { }
    }
}
