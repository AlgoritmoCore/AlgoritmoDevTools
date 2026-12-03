# Un front de mentira para las pruebas de FrontDeLaApp: "compila", escucha en el puerto y contesta 200 a todo.
param([int]$Puerto, [int]$Demora = 1, [switch]$Falla)
Write-Output "Building..."
Start-Sleep -Seconds $Demora
if ($Falla) {
    Write-Output "Program.cs(1,1): error CS1002: ; expected"
    Write-Output "Build FAILED."
    exit 1
}
$escucha = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $Puerto)
$escucha.Start()
Write-Output "Now listening on: http://127.0.0.1:$Puerto"
while ($true) {
    $cliente = $escucha.AcceptTcpClient()
    $flujo = $cliente.GetStream()
    $buffer = New-Object byte[] 4096
    [void]$flujo.Read($buffer, 0, 4096)
    $respuesta = [Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK`r`nContent-Length: 2`r`nConnection: close`r`n`r`nok")
    $flujo.Write($respuesta, 0, $respuesta.Length)
    $cliente.Close()
}
