// 引擎斜杠命令生成目录（GeneratedSlashCommandCatalog 兜底，JoinCode.ChatCommands 命名空间）
global using JoinCode.ChatCommands;

// DI/日志（原 modules/apps/gui 级 Directory.Build.props 的 Using Include，随迁）
global using Microsoft.Extensions.DependencyInjection;
global using Microsoft.Extensions.Logging;
global using Avalonia;
global using Avalonia.Controls;
global using Avalonia.Controls.ApplicationLifetimes;
global using Avalonia.Controls.Documents;
global using Avalonia.Controls.Templates;
global using Avalonia.Data.Converters;
global using Avalonia.Input;
global using Avalonia.Input.Platform;
global using Avalonia.Interactivity;
global using Avalonia.Layout;
global using Avalonia.Markup.Xaml;
global using Avalonia.Media;
global using Avalonia.Media.TextFormatting;
global using Avalonia.Media.Transformation;
global using Avalonia.Platform;
global using Avalonia.Styling;
global using Avalonia.Themes.Fluent;
global using Avalonia.Threading;
global using Avalonia.VisualTree;
// 引擎 DI 组装（Composition + 共享管道）
global using Core.DependencyInjection;
// 用户 settings.json 的 DTO 与路径（DSH 宿主启动期读模型目录）
global using Core.Configuration;
// Hosting 层读取 teammate 子会话列表
global using Core.Scheduling.Tasks;
global using Core.Utils;
global using Infrastructure.IO.Services.FileOps;
global using Infrastructure.IO.Services.Diff;
global using IO.FileSystem;
global using JoinCode.Abstractions.Attributes;
global using JoinCode.Abstractions.Configuration.AppData;
global using JoinCode.Abstractions.Configuration.FeatureFlags;
global using JoinCode.Abstractions.Configuration.Llm;
global using JoinCode.Abstractions.Configuration.Providers;
global using JoinCode.Abstractions.Configuration.Settings;
global using JoinCode.Abstractions.Ids;
global using JoinCode.Abstractions.Interfaces;
global using JoinCode.Abstractions.Values;
global using JoinCode.Abstractions.LLM;
global using JoinCode.Abstractions.LLM.Chat;
global using JoinCode.Abstractions.LLM.Execution;
global using JoinCode.Abstractions.State;
// Diff 模型（工具调用结果渲染）
global using JoinCode.Abstractions.Models.Diff;
global using JoinCode.Abstractions.Models.Goal;
global using JoinCode.Abstractions.Models.Interactive;
global using JoinCode.Abstractions.Security;
global using JoinCode.Abstractions.Security.Permission;
global using JoinCode.Abstractions.Security.Shell;
global using JoinCode.Abstractions.Tools;
global using JoinCode.Abstractions.UI;
global using JoinCode.Abstractions.Utils;
global using JoinCode.App.Builder;
global using JoinCode.BclBridge;
// 共享斜杠命令执行器（与 TUI 同一链路，engine 侧 SlashCommandRunner）
global using JoinCode.Cli.Commands;
global using JoinCode.Gui.Hosting;
global using JoinCode.Gui.Theming;
global using JoinCode.Pipelines;
global using JoinCode.Pipelines.Middlewares;
global using McpBridge;
global using System;
global using System.Collections.Concurrent;
global using System.Collections.Frozen;
global using System.Collections.Generic;
global using System.Collections.ObjectModel;
global using System.ComponentModel;
global using System.Diagnostics.CodeAnalysis;
global using System.IO.Compression;
global using System.Linq;
global using System.Net;
global using System.Net.Sockets;
global using System.Net.WebSockets;
global using System.Runtime.CompilerServices;
global using System.Text;
global using System.Text.Json;
global using System.Text.Json.Serialization;
global using System.Threading;
global using System.Threading.Tasks;
global using Microsoft.Web.WebView2.Core;
// WebUI 宿主（B2 路线，ADR 0138）
global using JoinCode.Gui.WebView;
// DSH 前端宿主（ADR 0143）
global using JoinCode.Gui.WebHost;
// 会话落盘服务的轻量实例（DSH 侧栏启动即读，不必等引擎组装完成）
global using TranscriptStore = State.TranscriptService;
