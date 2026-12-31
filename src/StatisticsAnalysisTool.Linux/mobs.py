# Branche l'onglet Mobs : à lancer depuis le dossier du dépôt.
base = 'src/StatisticsAnalysisTool.Linux/'
names = ('DamageMeter.cs', 'App.cs', 'StatisticsAnalysisTool.Linux.csproj')
files = {n: open(base + n, encoding='utf-8').read() for n in names}

def sub(f, a, b):
    if b in files[f]:
        return  # déjà fait
    assert files[f].count(a) == 1, f'Texte introuvable dans {f} : {a!r}. Rien n\'a été modifié.'
    files[f] = files[f].replace(a, b)

F = 'DamageMeter.cs'
sub(F, 'UpdateEconomy(code, p);\n', 'UpdateEconomy(code, p);\n            UpdateMobs(code, p);\n')
F = 'App.cs'
sub(F, 'EconomyPanel _economy = new();\n', 'EconomyPanel _economy = new();\n    private readonly MobPanel _mobStats = new();\n')
sub(F, '_ = Task.Run(Contents.LoadAsync);\n', '_ = Task.Run(Contents.LoadAsync);\n        _ = Task.Run(MobData.LoadAsync);\n')
sub(F, '_economy.Update(totals, sessions, highestRepair);\n', '_economy.Update(totals, sessions, highestRepair);\n        _mobStats.Update(_meter.Kills(period, _sessionFilter, content), hours);\n')
sub(F, 'Soon("Mobs")', 'Tab("Mobs", _mobStats)')
F = 'StatisticsAnalysisTool.Linux.csproj'
sub(F, '<PackageReference Include="Tmds', '<AvaloniaResource Include="..\\StatisticsAnalysisTool\\Assets\\MobAvatars\\*.png" Link="MobAvatars\\%(Filename)%(Extension)" />\n    <PackageReference Include="Tmds')

for name, text in files.items():
    open(base + name, 'w', encoding='utf-8').write(text)
print('Onglet Mobs branché.')
