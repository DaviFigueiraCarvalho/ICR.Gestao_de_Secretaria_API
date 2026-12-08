# Carrega o .env (KEY=VALUE, ignora comentários/linhas vazias) no processo e sobe a API.
Get-Content "$PSScriptRoot\.env" | ForEach-Object {
  if ($_ -match '^\s*([^#=\s][^=]*)=(.*)$') {
    [Environment]::SetEnvironmentVariable($Matches[1].Trim(), $Matches[2].Trim(), 'Process')
  }
}
dotnet run --project "$PSScriptRoot\ICR.API" --launch-profile http
