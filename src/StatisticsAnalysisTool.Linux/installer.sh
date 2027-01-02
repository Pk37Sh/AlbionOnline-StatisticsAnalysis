#!/bin/bash
# Installe (ou met à jour) Albion Stats et l'ajoute au menu des applications.
set -e
cd "$(dirname "$0")"

dossier="$HOME/.local/share/albion-stats"
menu="$HOME/.local/share/applications"

# --- Vérification des dépendances, avant de toucher à quoi que ce soit ---
export PATH="$PATH:/sbin:/usr/sbin" # ldconfig et setcap y sont sur certaines distributions
manque=()

bibliotheque() { ldconfig -p | grep -q "$1\.so"; }

sdk=$( { dotnet --list-sdks 2>/dev/null || true; } | cut -d. -f1 | sort -n | tail -1)
[ "${sdk:-0}" -ge 10 ] || manque+=("SDK .NET 10 ou plus récent")
bibliotheque libpcap || manque+=("libpcap (lecture des paquets du jeu)")
command -v setcap >/dev/null || manque+=("setcap (autorisation de capture)")
command -v sudo >/dev/null || manque+=("sudo")
for lib in libfontconfig libX11 libICE libSM; do
    bibliotheque "$lib" || manque+=("$lib (affichage)")
done

if [ ${#manque[@]} -gt 0 ]; then
    echo "Installation impossible, il manque :"
    printf '  - %s\n' "${manque[@]}"
    echo
    if command -v apt >/dev/null; then
        echo "Installe tout avec :"
        echo "  sudo apt install dotnet-sdk-10.0 libpcap0.8 libcap2-bin libfontconfig1 libx11-6 libice6 libsm6"
    elif command -v dnf >/dev/null; then
        echo "Installe tout avec :"
        echo "  sudo dnf install dotnet-sdk-10.0 libpcap libcap fontconfig libX11 libICE libSM"
    elif command -v pacman >/dev/null; then
        echo "Installe tout avec :"
        echo "  sudo pacman -S --needed dotnet-sdk libpcap libcap fontconfig libx11 libice libsm"
    else
        echo "Installe ces éléments avec le gestionnaire de paquets de ta distribution."
    fi
    echo "Si le paquet .NET 10 est introuvable : https://learn.microsoft.com/dotnet/core/install/linux"
    exit 1
fi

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
