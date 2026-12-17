# Chat Minimize

An unofficial Windows x64 mod for Everywhere. Adds a minimize button to the left of Close in the floating chat window. Use the Windows taskbar to restore the same chat.

Build with the .NET 11 SDK: `dotnet build -c Release -t:EverywherePack`. Use `-p:EverywhereHost="path"` if Everywhere is installed elsewhere. Import the generated ZIP under **Mods → Import**.

The manifest accepts Everywhere `1.0.x` (including `1.0.0` prereleases) and Mod API `1.x`. Tested on `1.0.0-canary.20261215.41`. If the title bar or focus handling differs on another host, the mod skips adding the button and logs a warning. It does not read chat content, use the network, or collect data.

Disabling or updating the mod may require restarting Everywhere to finish unloading it.