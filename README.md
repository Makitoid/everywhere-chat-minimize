# Chat Minimize

An unofficial Windows x64 mod for Everywhere. Adds a minimize button to the left of Close in the floating chat window. Use the Windows taskbar to restore the same chat.

Build with the .NET 11 SDK against Everywhere `1.0.0-canary.20261215.41`: `dotnet build -c Release -t:EverywherePack`. Use `-p:EverywhereHost="path"` if Everywhere is installed elsewhere. Import the generated ZIP under **Mods → Import**.

This mod targets a specific host version because it uses the floating chat title bar structure and focus handling. It does not read chat content, use the network, or collect data.

Disabling or updating the mod may require restarting Everywhere to finish unloading it.