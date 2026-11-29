using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

// Metadata only: never load or execute an assembly from a release package.
try
{
    using var stream = File.OpenRead(args[0]);
    using var pe = new PEReader(stream);
    var metadata = pe.GetMetadataReader();
    var assembly = metadata.GetAssemblyDefinition();
    string? changelog = null;
    foreach (var handle in metadata.ManifestResources)
    {
        var resource = metadata.GetManifestResource(handle);
        if (metadata.GetString(resource.Name) != "Burntime.Changelog") continue;
        if (changelog is not null) throw new InvalidDataException("Duplicate changelog resource.");
        if (!resource.Implementation.IsNil) throw new InvalidDataException("Changelog is not embedded.");
        var directory = pe.PEHeaders.CorHeader!.ResourcesDirectory;
        var reader = pe.GetSectionData(directory.RelativeVirtualAddress)
            .GetReader(checked((int)resource.Offset), checked(directory.Size - (int)resource.Offset));
        int length = reader.ReadInt32();
        changelog = Convert.ToBase64String(reader.ReadBytes(length));
    }
    string? information = null;
    foreach (var handle in assembly.GetCustomAttributes())
    {
        var attribute = metadata.GetCustomAttribute(handle);
        if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
        var constructor = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor);
        if (constructor.Parent.Kind != HandleKind.TypeReference) continue;
        var type = metadata.GetTypeReference((TypeReferenceHandle)constructor.Parent);
        if (metadata.GetString(type.Name) != "AssemblyInformationalVersionAttribute") continue;
        var blob = metadata.GetBlobReader(attribute.Value);
        if (blob.ReadUInt16() != 1) throw new InvalidDataException("Invalid version attribute.");
        information = blob.ReadSerializedString();
    }
    File.WriteAllText(args[1], JsonSerializer.Serialize(new {
        name = metadata.GetString(assembly.Name),
        version = assembly.Version.ToString(),
        informationalVersion = information,
        changelog
    }));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"Cannot inspect embedded release resource: {error.Message}");
    return 1;
}
