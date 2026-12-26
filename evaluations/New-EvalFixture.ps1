# Writes the folder the questions in aidevtools.xml are about. Not committed as files: the lite gate would flag its deliberate faults.
param([Parameter(Mandatory)][string]$Path)
try {
    if (Test-Path $Path) { throw "$Path already exists. Pass a new folder." }

    function New-File([string]$Name, [string]$Text) {
        $full = Join-Path $Path $Name
        New-Item -ItemType Directory -Force (Split-Path $full) | Out-Null
        [IO.File]::WriteAllText($full, ($Text -replace "`r`n", "`n") + "`n")
    }

    function New-Project([string]$Name, [string]$Framework, [string]$Properties, [string[]]$References, [bool]$IsTest) {
        $items = ($References | Where-Object { $_ } | ForEach-Object { "    <ProjectReference Include=`"..\$_\$_.csproj`" />" }) -join "`n"
        if ($IsTest) { $items += "`n    <PackageReference Include=`"Microsoft.NET.Test.Sdk`" Version=`"17.11.0`" />" }
        New-File "$Name/$Name.csproj" @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>$Framework</TargetFramework>
$Properties
  </PropertyGroup>
  <ItemGroup>
$items
  </ItemGroup>
</Project>
"@
    }

    function New-Resx([string]$Name, [System.Collections.Specialized.OrderedDictionary]$Values) {
        $data = ($Values.Keys | ForEach-Object { "  <data name=`"$_`" xml:space=`"preserve`"><value>$($Values[$_])</value></data>" }) -join "`n"
        New-File $Name "<?xml version=`"1.0`" encoding=`"utf-8`"?>`n<root>`n$data`n</root>"
    }

    $strict = "    <Nullable>enable</Nullable>`n    <ImplicitUsings>enable</ImplicitUsings>"
    $loose = "    <ImplicitUsings>enable</ImplicitUsings>"

    New-Project 'Core' 'net10.0' $strict @() $false
    New-Project 'Billing' 'net10.0' $loose @('Core') $false
    New-Project 'Shop' 'net8.0' $strict @('Billing') $false
    New-Project 'Admin' 'net10.0' $strict @('Core') $false
    New-Project 'Export' 'net8.0' $loose @() $false
    New-Project 'Core.Tests' 'net10.0' $strict @('Core') $true
    New-Project 'Billing.Tests' 'net10.0' $strict @('Billing') $true
    New-Project 'Shop.Tests' 'net8.0' $strict @('Shop') $true
    New-Project 'Admin.Tests' 'net10.0' $strict @('Admin') $true
    New-Project 'Export.Tests' 'net10.0' $strict @('Export') $true

    New-File '.aidevhelpers/project-standards.json' @"
{
  "baseFramework": "net10.0",
  "properties": { "Nullable": "enable", "ImplicitUsings": "enable" },
  "analyzers": [],
  "exceptions": [ { "project": "Export/Export.csproj", "framework": "net8.0", "reason": "Runs on an old server." } ]
}
"@

    New-File 'Shop/Strings.cs' @"
namespace Shop;

internal static class Strings
{
    public static string Get(string name) => name;
    public static string Format(string name, params object[] args) => name;
}
"@
    New-File 'Shop/Checkout.cs' @"
using System.Globalization;

namespace Shop;

public sealed class Checkout
{
    public string Title() => Strings.Get("CheckoutTitle");
    public string Total(decimal amount) => Strings.Format("TotalDue", amount.ToString());
    public string Empty() => Strings.Get("CartEmpty");
    public string Thanks(string name) => Strings.Format("ThankYou", name);
    public string Retry() => Strings.Get("PaymentRetry");
    public string Fail() => "The payment did not go through";
    public string Wait() => "Please wait a moment";
    public bool IsCoupon(string code) => code.StartsWith("SAVE");
    public decimal Read(string text) => decimal.Parse(text);
    public string Code(string text) => text.ToUpper();
    public string Safe(string text) => text.ToUpper(CultureInfo.InvariantCulture);
}
"@
    New-Resx 'Shop/Resources/Strings.resx' ([ordered]@{ CheckoutTitle = 'Checkout'; TotalDue = 'Total due: {0}'; CartEmpty = 'Your cart is empty'; ThankYou = 'Thank you, {0}'; OldBanner = 'Summer sale'; OldFooter = 'All rights reserved' })
    New-Resx 'Shop/Resources/Strings.de.resx' ([ordered]@{ CheckoutTitle = 'Kasse'; TotalDue = 'Zu zahlen'; CartEmpty = 'Ihr Warenkorb ist leer'; ThankYou = 'Danke, {0}'; OldBanner = 'Sommerschlussverkauf' })
    New-Resx 'Shop/Resources/Strings.fr.resx' ([ordered]@{ CheckoutTitle = 'Paiement'; TotalDue = 'Total : {0}'; CartEmpty = 'Your cart is empty'; Extra = 'En trop' })

    "Fixture written to $Path"
} catch {
    Write-Error $_
    Read-Host 'Failed. Press Enter'
    exit 1
}