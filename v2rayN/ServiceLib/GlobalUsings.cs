global using System.Collections.Concurrent;
global using System.Collections.ObjectModel;
global using System.Collections.Specialized;
global using System.ComponentModel;
global using System.Diagnostics;
global using System.Net;
global using System.Net.NetworkInformation;
global using System.Net.Sockets;
global using System.Reflection;
global using System.Runtime.InteropServices;
global using System.Runtime.Versioning;
global using System.Security.Cryptography;
global using System.Text;
global using System.Text.Encodings.Web;
global using System.Text.Json;
global using System.Text.Json.Nodes;
global using System.Text.Json.Serialization;
global using System.Text.RegularExpressions;
global using ReactiveUI;
global using ReactiveUI.Primitives;
global using ReactiveUI.Primitives.Concurrency;
global using ReactiveUI.Primitives.Disposables;
global using ReactiveUI.Primitives.Extensions;
global using ReactiveUI.Primitives.Signals;
global using ReactiveUI.SourceGenerators;
global using ServiceLib.Aether; // PattN: the fork's Aether code
global using ServiceLib.Base;
global using ServiceLib.Common;
global using ServiceLib.Enums;
global using ServiceLib.Events;
global using ServiceLib.Handler;
global using ServiceLib.Handler.Builder;
global using ServiceLib.Handler.Fmt;
global using ServiceLib.Handler.SysProxy;
global using ServiceLib.Handler.Data;
global using ServiceLib.Helper;
global using ServiceLib.Manager;
global using ServiceLib.Models.Configs;
global using ServiceLib.Models.CoreConfigs;
global using ServiceLib.Models.Dto;
global using ServiceLib.Models.Entities;
global using ServiceLib.Resx;
global using ServiceLib.Services;
global using ServiceLib.Services.CoreConfig;
global using ServiceLib.Services.GitHub;
global using ServiceLib.Services.PerApp; // SaeidP: Per-App picker catalog
global using ServiceLib.Services.Diagnostics; // SaeidP S7: diagnostics
global using ServiceLib.Services.Smart; // SaeidP S8: smart select + Iran preset
global using ServiceLib.Services.Resilient; // SaeidP S9: resilient sub update + large-list pack
global using ServiceLib.Services.CoreRouting; // SaeidP S10: auto protocol -> core routing
global using ServiceLib.Services.DirectExceptions;
global using ServiceLib.Services.SubCategories;
global using ServiceLib.Services.CleanIp; // SaeidP Sp2: clean IP scanner
global using ServiceLib.Services.CfDialMode; // SaeidP: reversible Cloudflare dialMode preset
global using ServiceLib.Services.LeakGuard; // SaeidP: DNS/IPv6 leak guard
global using ServiceLib.Services.Favorites; // SaeidP S28: Favorites // SaeidP S25: subscription categories // SaeidP S21: «استثناهای مستقیم»
global using ServiceLib.Services.Statistics;
global using ServiceLib.Services.SpeedTest; // SaeidP S32: download+upload speed test
global using ServiceLib.Services.SelfUpdate; // SaeidP S33: in-app self-update
global using SaeidP.SelfUpdate; // SaeidP S33: shared with AmazTool
global using SQLite;
global using ServiceLib.Services.NetPresets; // SaeidP Sp2: live network presets
global using ServiceLib.Services.Rescue; // SaeidP Sp8: Rescue Tools, encrypted survival bundle, network radar pack
