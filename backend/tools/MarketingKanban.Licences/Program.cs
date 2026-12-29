using MarketingKanban.Licences;

if (args is not [var published])
{
    Console.Error.WriteLine("Usage: MarketingKanban.Licences <the folder dotnet publish wrote to>");
    return 2;
}

try
{
    var packages = Environment.GetEnvironmentVariable("NUGET_PACKAGES") is { Length: > 0 } folder ? folder : LicenceList.DefaultPackages;
    var file = Path.Combine(published, "licences.txt");
    File.WriteAllText(file, LicenceList.Of(Directory.GetFiles(published, "*.deps.json").Single(), packages));
    Console.WriteLine($"Wrote {file}");
    return 0;
}
catch (LicenceException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
