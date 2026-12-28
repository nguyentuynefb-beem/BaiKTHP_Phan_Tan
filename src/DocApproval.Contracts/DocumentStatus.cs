using System.Text.Json.Serialization;

namespace DocApproval.Contracts;

[JsonConverter(typeof(JsonStringEnumConverter<DocumentStatus>))]
public enum DocumentStatus
{
    Draft,
    Submitted,
    Approved,
    Rejected
}
