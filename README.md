AlbionOnline - Statistics Analysis (Linux)
===================

Portage Linux de l'outil « AlbionOnline - Statistics Analysis Tool ».

## Dépendances nécessaires

- SDK .NET 10 ou plus récent
- libpcap et setcap (lecture des paquets du jeu)
- fontconfig, libX11, libICE, libSM (affichage)
- sudo et une connexion Internet

Ubuntu, Debian, Mint :

    sudo apt install git dotnet-sdk-10.0 libpcap0.8 libcap2-bin libfontconfig1 libx11-6 libice6 libsm6

Fedora :

    sudo dnf install git dotnet-sdk-10.0 libpcap libcap fontconfig libX11 libICE libSM

Arch, Manjaro :

    sudo pacman -S --needed git dotnet-sdk libpcap libcap fontconfig libx11 libice libsm

Si le paquet .NET 10 est introuvable : https://learn.microsoft.com/dotnet/core/install/linux

## Installation

    git clone https://github.com/Pk37Sh/AlbionOnline-StatisticsAnalysis.git
    cd AlbionOnline-StatisticsAnalysis
    bash src/StatisticsAnalysisTool.Linux/installer.sh

Le script vérifie les dépendances, compile l'application et l'ajoute au menu sous le nom « Albion Stats ».
Il demande le mot de passe `sudo` pour autoriser la capture réseau sans lancer l'application en administrateur.

## Mise à jour

    git pull
    bash src/StatisticsAnalysisTool.Linux/installer.sh
