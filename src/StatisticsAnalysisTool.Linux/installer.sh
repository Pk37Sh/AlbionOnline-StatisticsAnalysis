#!/bin/bash
# Installe (ou met à jour) Albion Stats et l'ajoute au menu des applications.
set -e
cd "$(dirname "$0")"

dossier="$HOME/.local/share/albion-stats"
menu="$HOME/.local/share/applications"

dotnet publish -c Release -o "$dossier"
# Autorise la capture réseau sans lancer l'application avec sudo.
sudo setcap cap_net_raw+ep "$dossier/StatisticsAnalysisTool.Linux"

mkdir -p "$menu"
cat > "$menu/albion-stats.desktop" <<FIN
[Desktop Entry]
Type=Application
Name=Albion Stats
Comment=Statistiques pour Albion Online
Exec="$dossier/StatisticsAnalysisTool.Linux"
Icon=utilities-system-monitor
Categories=Game;Utility;
Terminal=false
FIN

echo "Terminé : cherche « Albion Stats » dans le menu des applications."
