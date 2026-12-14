using System.Reflection;
using System.Text;
using TmrOverlay.Core.OverlayBridge;
using Xunit;

namespace TmrOverlay.App.Tests.OverlayBridge;

/// <summary>
/// The room-authority JSON shape is durable user data even though all of its values are public.
/// Keep this explicit review gate close to the owning contract rather than silently accepting a
/// serializer-shape change as a routine fixture refresh.
/// </summary>
public sealed class OverlayBridgeRoomAuthoritySchemaCompatibilityTests
{
    private const string ExpectedFormatOneSchema = """
OverlayBridgeRoomAuthorityPersistenceRecord
  ApprovedMembers: OverlayBridgePersistedMemberRecord[]
  CurrentPolicyEpoch: long
  FormatVersion: int
  HighestPolicyEpoch: long
  OwnerDeviceId: string
  OwnerSubjectPublicKeyInfo: byte[]
  RevokedMembers: OverlayBridgePersistedRevocationRecord[]
  RoomId: string
  RoomInstanceId: string
  SignedPolicyBytes: byte[]
  SignedPolicySignature: byte[]
OverlayBridgePersistedMemberRecord
  DeviceId: string
  GrantedCapabilities: OverlayBridgeCapability
  Role: OverlayBridgeMemberRole
  SubjectPublicKeyInfoSha256: byte[]
OverlayBridgePersistedRevocationRecord
  DeviceId: string
  RevokedAtPolicyEpoch: long
  SubjectPublicKeyInfoSha256: byte[]
""";

    [Fact]
    public void FormatOneSchema_HasExplicitCompatibilityReview()
    {
        var current = BuildSchema(
            typeof(OverlayBridgeRoomAuthorityPersistenceRecord),
            typeof(OverlayBridgePersistedMemberRecord),
            typeof(OverlayBridgePersistedRevocationRecord));

        Assert.True(
            Normalize(ExpectedFormatOneSchema) == Normalize(current),
            "The Overlay Bridge room-authority persistence shape changed. Before updating this snapshot, decide whether OverlayBridgeRoomAuthorityState.CurrentFormatVersion must bump; add a compatible reader or explicit fail-closed path; update docs/data-contracts.md and fixtures/data-contracts/v1.3.0; then refresh this expected schema.");
    }

    private static string BuildSchema(params Type[] types)
    {
        var builder = new StringBuilder();
        foreach (var type in types)
        {
            builder.AppendLine(type.Name);
            foreach (var property in type
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .Where(property => property.GetIndexParameters().Length == 0)
                .OrderBy(property => property.Name, StringComparer.Ordinal))
            {
                builder.Append("  ");
                builder.Append(property.Name);
                builder.Append(": ");
                builder.AppendLine(FormatType(property.PropertyType));
            }
        }

        return builder.ToString();
    }

    private static string FormatType(Type type)
    {
        var nullableInner = Nullable.GetUnderlyingType(type);
        if (nullableInner is not null)
        {
            return $"{FormatType(nullableInner)}?";
        }

        if (type.IsArray)
        {
            return $"{FormatType(type.GetElementType()!)}[]";
        }

        return type == typeof(int) ? "int"
            : type == typeof(long) ? "long"
            : type == typeof(string) ? "string"
            : type == typeof(byte) ? "byte"
            : type.Name;
    }

    private static string Normalize(string value) =>
        value.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
}
