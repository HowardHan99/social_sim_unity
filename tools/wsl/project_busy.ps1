# Prints how many Unity processes have the SEAN controlled project open (0 = free).
$n = (Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" | Where-Object { $_.CommandLine -match 'SEAN-SOCIAL-REASONING-controlled' } | Measure-Object).Count
Write-Output $n
