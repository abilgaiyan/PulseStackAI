[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $ManifestPath
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

function Invoke-Checked {
    param([string] $FilePath, [string[]] $Arguments)
    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "'$FilePath $($Arguments -join ' ')' failed with exit code $LASTEXITCODE."
    }
}

$ManifestPath = (Resolve-Path -LiteralPath $ManifestPath).Path
$root = Join-Path ([System.IO.Path]::GetTempPath()) ("pulsestack-scripted-consumer-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $root | Out-Null
try {
    $feed = Join-Path $root "feed"
    $cache = Join-Path $root "packages"
    $data = Join-Path $root "data"
    $project = Join-Path $root "ScriptedConsumer.csproj"
    $config = Join-Path $root "NuGet.Config"

    # Reuse the existing immutable publication authority to admit the exact artifact bytes.
    & (Join-Path $PSScriptRoot "../Publish-LocalPackages.ps1") -ManifestPath $ManifestPath -FeedPath $feed
    $manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
    $version = [string]$manifest.packageVersion
    if ($manifest.productionKind -cne "development" -or
        $version -cne "$($manifest.versionPrefix)-dev.$($manifest.sourceCommit)") {
        throw "Expected a verified exact-commit development package set."
    }

    $escapedFeed = [System.Security.SecurityElement]::Escape($feed)
    @"
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="pulsestack" value="$escapedFeed" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="pulsestack">
      <package pattern="PulseStack.*" />
    </packageSource>
    <packageSource key="nuget.org">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
"@ | Set-Content -LiteralPath $config -Encoding utf8

    @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <AssemblyName>ScriptedConsumer</AssemblyName>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="PulseStack.Abstractions" Version="[$version]" />
    <PackageReference Include="PulseStack.Core" Version="[$version]" />
    <PackageReference Include="PulseStack.Agents" Version="[$version]" />
  </ItemGroup>
</Project>
"@ | Set-Content -LiteralPath $project -Encoding utf8

    @'
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using PulseStack.Abstractions.Assets;
using PulseStack.Abstractions.Persistence.AIAssets.Catalog;
using PulseStack.Abstractions.Persistence.AIAssets.Mapping;
using PulseStack.Abstractions.Persistence.AIAssets.Storage;
using PulseStack.Abstractions.Runtime.Application;
using PulseStack.Abstractions.Runtime.Invocation.Application;
using PulseStack.Abstractions.Workflows;
using PulseStack.Core.Assets;
using PulseStack.Core.DependencyInjection;
using PulseStack.Core.Testing;
using PulseStack.Agents.DependencyInjection;

Require(args.Length == 2 && (args[0] == "prepare" || args[0] == "execute"), "phase and data path required");
var phase = args[0];
var root = args[1];
var projectId = Id("10000000-0000-0000-0000-000000000004");
var workflowId = Id("10000000-0000-0000-0000-000000000003");
var projectKey = new AssetDefinitionKey(AssetType.Project, projectId, AssetVersion.Initial);
var workflowKey = new AssetDefinitionKey(AssetType.Workflow, workflowId, AssetVersion.Initial);
var clients = new List<ScriptedChatClient>();

var services = new ServiceCollection();
services.AddPulseStack();
services.AddPulseStackAgents();
services.AddPulseStackWorkflows();
services.AddFileAIAssetStorage(Path.Combine(root, "assets"),
    new AIAssetStorageOptions { MaximumRepresentationSizeBytes = 1024 * 1024 });
services.AddFileAIAssetCatalog(Path.Combine(root, "catalog"));
services.AddAIAssetGraphLoading();
services.UseScriptedModel("offline", () =>
{
    Require(phase == "execute", "authoring must not realize a model");
    var client = ScriptedChatClient.FromResponses([
        () => throw new TimeoutException("scripted failure"),
        () => new ChatResponse(new ChatMessage(ChatRole.Assistant, "inspection complete"))
        {
            Usage = new UsageDetails { InputTokenCount = 5, OutputTokenCount = 2, TotalTokenCount = 7 }
        }]);
    clients.Add(client);
    return client;
});
await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

if (phase == "prepare")
{
    var model = provider.GetRequiredService<ModelAssetFactory>().Create(
        Id("10000000-0000-0000-0000-000000000001"), new ModelAssetOptions("Scripted", "offline"));
    var agent = new AgentDefinitionFactory().Create(
        Id("10000000-0000-0000-0000-000000000002"), new AgentDefinitionOptions
        {
            Name = "Inspector",
            Goal = "Inspect the supplied machine status.",
            Role = "Inspector",
            Model = Reference(model)
        });
    var workflow = provider.GetRequiredService<WorkflowAssetFactory>().Create(
        workflowId, new IdentityCompleteWorkflowAssetOptions
        {
            Name = "Inspection workflow",
            Steps =
            [
                DurableWorkflowStep.Retry(
                    new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000001")),
                    DurableWorkflowStep.Run(
                        new WorkflowStepId(Guid.Parse("20000000-0000-0000-0000-000000000002")),
                        Reference(agent)),
                    maxAttempts: 2)
            ]
        });
    var project = provider.GetRequiredService<ProjectAssetFactory>().Create(
        projectId, new ProjectAssetOptions
        {
            Name = "Inspection application",
            EntryWorkflow = Reference(workflow),
            OwnedAssets = [Reference(model), Reference(agent), Reference(workflow)]
        });
    Require(AssetDefinitionKey.From(project) == projectKey, "stable Project key");
    IAsset[] assets = [model, agent, workflow, project];
    var mapper = provider.GetRequiredService<IAIAssetDocumentMapper>();
    var writer = provider.GetRequiredService<IAIAssetWriter>();
    var publisher = provider.GetRequiredService<IAIAssetPublisher>();
    foreach (var asset in assets)
        Require(await writer.WriteAsync(AssetDefinitionKey.From(asset), mapper.ToDocument(asset))
            == AIAssetWriteResult.Created, "store definition");
    foreach (var asset in assets)
        Require(await publisher.PublishAsync(AssetDefinitionKey.From(asset))
            == AIAssetPublicationResult.Published, "publish definition");
    Require(clients.Count == 0, "no execution during preparation");
    Console.WriteLine("Scripted package consumer preparation: PASS");
}
else
{
    // This process receives only the persistent directory and the known Project key.
    await using var scope = provider.CreateAsyncScope();
    var outcome = await scope.ServiceProvider.GetRequiredService<IApplicationOperation>()
        .ExecuteAsync(projectKey, new ApplicationInvocationRequest("inspect press"));
    if (outcome is not ApplicationOperationResult.InvocationOutcome invocation)
        throw new InvalidOperationException($"Unexpected application outcome: {outcome}");
    var result = invocation.Result;
    Require(result.Success && result.FinalOutput == "inspection complete", "workflow output");
    Require(AssetDefinitionKey.From(result.Project) == projectKey, "Project provenance");
    Require(AssetDefinitionKey.From(result.EntryWorkflow) == workflowKey, "Workflow provenance");
    Require(result.Steps.Count == 1 && result.Steps[0].Success && result.Steps[0].Failures.Count == 0,
        "recovered retry step");
    Require(result.Usage is { Provider: "Scripted", Model: "offline", TotalTokens: 7, IsPartial: true },
        "partial usage after recovery");
    Require(result.Cost is null, "no fabricated cost");
    Require(clients.Count == 1 && clients[0].Requests.Count == 2 && clients[0].RemainingResponses == 0,
        "exactly two attempts against one scripted client");
    Require(clients[0].Requests.All(request => request.Messages.Last() == "inspect press"),
        "input forwarded on both attempts");
    var preparer = scope.ServiceProvider.GetRequiredService<IApplicationPreparer>();
    var invoker = scope.ServiceProvider.GetRequiredService<IApplicationInvoker>();
    var prepared = await preparer.PrepareAsync(projectKey);
    if (prepared is not ApplicationPreparationResult.Success success)
        throw new InvalidOperationException($"Unexpected preparation outcome: {prepared}");
    Require(clients.Count == 2 && clients[1].Requests.Count == 0 && clients[1].RemainingResponses == 2,
        "preparation does not invoke model");
    Require(AssetDefinitionKey.From(success.Application.Project) == projectKey, "prepared Project provenance");
    Require(AssetDefinitionKey.From(success.Application.EntryWorkflow) == workflowKey, "prepared Workflow provenance");
    var explicitResult = await invoker.InvokeAsync(success.Application,
        new ApplicationInvocationRequest("explicit inspection"));
    Require(explicitResult.Success && explicitResult.FinalOutput == "inspection complete",
        "explicit invocation output");
    Require(explicitResult.Usage is { TotalTokens: 7, IsPartial: true }, "explicit invocation accounting");
    Require(clients.Count == 2 && clients[1].Requests.Count == 2 && clients[1].RemainingResponses == 0,
        "explicit invocation consumes only prepared client script");
    Require(clients[1].Requests.All(request => request.Messages.Last() == "explicit inspection"),
        "explicit invocation input");
    Console.WriteLine("Prepared exact-package consumer invocation: PASS");
    Console.WriteLine("Scripted package consumer execution: PASS");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException($"Consumer conformance failed: {message}");
}

static AssetId Id(string value) => new(Guid.Parse(value));
static AssetReference Reference(IAsset asset) => new(asset.Type, asset.Id, asset.Urn, asset.Version);
'@ | Set-Content -LiteralPath (Join-Path $root "Program.cs") -Encoding utf8

    Push-Location $root
    try {
        Invoke-Checked dotnet @("restore", $project, "--configfile", $config, "--packages", $cache, "--no-http-cache")
        $assets = Get-Content -LiteralPath (Join-Path $root "obj/project.assets.json") -Raw | ConvertFrom-Json -AsHashtable
        $expectedIds = @("PulseStack.Abstractions", "PulseStack.Core", "PulseStack.Agents")
        $frameworkLibraries = @($assets.libraries.Keys | Where-Object { $_ -like "PulseStack.*/*" })
        if ($frameworkLibraries.Count -ne $expectedIds.Count) {
            throw "Unexpected number of restored PulseStack packages: $($frameworkLibraries.Count)."
        }
        foreach ($id in $expectedIds) {
            $key = "$id/$version"
            if ($key -cnotin $frameworkLibraries -or $assets.libraries[$key].type -cne "package") {
                throw "Expected exact package '$key', not a project reference or another package version."
            }
            $entry = @($manifest.packages | Where-Object { $_.id -ceq $id })
            if ($entry.Count -ne 1) { throw "Missing package manifest entry for '$id'." }
            $lowerId = $id.ToLowerInvariant()
            $cachedPackage = Join-Path $cache "$lowerId/$version/$lowerId.$version.nupkg"
            $hash = (Get-FileHash -LiteralPath $cachedPackage -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($hash -cne $entry[0].sha256) {
                throw "Restored package '$id' differs from the verified artifact."
            }
        }
        Invoke-Checked dotnet @("build", $project, "--configuration", "Release", "--no-restore")
        $assembly = Join-Path $root "bin/Release/net10.0/ScriptedConsumer.dll"
        Invoke-Checked dotnet @($assembly, "prepare", $data)
        Invoke-Checked dotnet @($assembly, "execute", $data)
        Write-Host "Scripted exact-package consumer conformance: PASS ($version)"
    }
    finally {
        Pop-Location
    }
}
finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
