param([Parameter(Mandatory=$true)][string]$QualificationRoot)
$ErrorActionPreference='Stop'
$source=[IO.File]::ReadAllText((Join-Path (Get-Location) 'tests/studio-assistant-restore-004.ps1'))
$helpers=$source.Substring(0,$source.IndexOf("Wait-Until {Has 'Ollama · connecté'}"))
& ([scriptblock]::Create($helpers + @'
Wait-Until {Has 'Ollama · connecté'} 'Ollama unavailable' 30
Require ([RestoreCapture]::GetDpiForWindow($p.MainWindowHandle) -eq 144) '150% DPI'
Click 'Assistant'
Choose 'Modèle conversationnel' 'qwen3.5:9b'
(Value 'Votre texte').SetValue('Explique en deux phrases le fonctionnement des étoiles.')
Click 'Envoyer'; Wait-Until {Has '^Réponse terminée\.'} 'Assistant failed'
(Value 'Votre texte').SetValue('Pourquoi les étoiles brillent-elles ?')
Click 'Envoyer'; Wait-Until {(Has '^Réponse terminée\.') -and (Has 'Pourquoi les étoiles brillent-elles')} 'History failed'
Require (Has 'fonctionnement des étoiles') 'Previous question visible'
Capture 'assistant.png'
Transform 'Corriger' 'Les enfant regardes les oiseau.'
Require ((Value 'Réponse ou proposition').Current.Value -match 'Les enfants regardent les oiseaux') 'Spelling correction'
Transform 'Reformuler' 'La bibliothèque prête des livres aux habitants.'
Choose 'Langue cible de traduction' 'Anglais'
Transform 'Traduire' 'Bonjour, le chat dort sur le canapé.'
Require ((Value 'Réponse ou proposition').Current.Value -match 'cat') 'English translation'
(Value 'Votre texte').SetValue('La bibliothèque ouvre lundi. Elle prête des livres aux habitants. Elle organise des ateliers de lecture chaque mercredi.')
Click 'Synthèse'; Wait-Until {(Has 'Synthèse prête|Synthèse incomplète') -and (Find 'Envoyer' $button).Current.IsEnabled} 'Summary not completed' 140
Require ((Value 'Réponse ou proposition').Current.Value.Length -gt 0) 'Integrated summary result'
Require (Has 'Sources et passages exacts') 'Summary source panel'
Click 'Programmation'; Choose 'Modèle de programmation' 'qwen3.5:9b'; Choose 'Profil de programmation' 'Équilibré'
(Value 'Demande de programmation').SetValue('Donne-moi un programme C++ minimal qui affiche Bonjour, explique en trois points son fonctionnement et montre comment le compiler sous Windows. Utilise deux blocs de code, cpp bonjour.cpp et powershell, avec une explication concise.')
Click 'Envoyer'; Wait-Until {Has '^Réponse terminée\.'} 'Programming failed'
Require (@(All|Where-Object {$_.Current.Name -eq 'Copier le code' -and $_.Current.ControlType -eq $button}).Count -ge 2) 'Code blocks copy'
Require (@(All|Where-Object {$_.Current.Name -eq 'Enregistrer le code' -and $_.Current.ControlType -eq $button}).Count -ge 2) 'Code blocks save'
$top=Find '↑ Début' $button; if($top.Current.IsEnabled){$top.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
Capture 'programmation.png'
$bottom=Find '↓ Fin' $button; if($bottom.Current.IsEnabled){$bottom.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
Capture 'programmation-code.png'
Click 'Documents'; (Value 'Titre du document').SetValue('Bibliothèque de Valmont — exemple fictif'); (Value 'Texte du document').SetValue('La bibliothèque de Valmont ouvre du lundi au samedi. Elle organise un atelier de lecture chaque mercredi à 15 heures. Les livres sont prêtés pendant trois semaines.')
Click "Ajouter à l’index"; Start-Sleep -Seconds 2; Wait-Until {Has 'Bibliothèque de Valmont'} 'Document absent' 30
Capture 'documents.png'
Click 'Paramètres'; Click 'Ouvrir les réglages IA locale'; Wait-Until {Has 'API · prête|API · prêt|API · connectée|API · connecté'} 'Local AI connection' 30
Capture 'ia-locale.png'
Click 'Assistant'; Click 'Ce modèle sur mon PC'; Wait-Until {Find 'Ce modèle sur mon PC' ([Windows.Automation.ControlType]::Window)} 'Diagnostic dialog absent' 15
All | Where-Object {$_.Current.ControlType -eq $button -or $_.Current.ControlType -eq [Windows.Automation.ControlType]::Window} | Select-Object -Last 25 | ForEach-Object {$_.Current.Name}
'@)) -QualificationRoot $QualificationRoot
