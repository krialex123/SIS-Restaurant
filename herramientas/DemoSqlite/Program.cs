if (args.Length != 1 || !Guid.TryParseExact(args[0], "N", out var id))
    throw new ArgumentException("Ejecute scripts/preparar-demo.ps1 desde PowerShell.");
string raiz = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
if (string.IsNullOrEmpty(raiz)) throw new IOException("No se encontró la carpeta local.");
string dir = Path.Combine(raiz, "SIS-Restaurant", "demo", id.ToString("N"));
var claves = DatosHistoricosDemo.Crear(dir);
Console.WriteLine("Solo para pruebas. Guarda estas claves localmente y no las incluyas en capturas.");
foreach (var usuario in claves) Console.WriteLine($"{usuario.Key}  {usuario.Value}");
