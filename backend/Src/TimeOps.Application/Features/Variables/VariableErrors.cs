using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Variables;

public static class VariableErrors
{
    public static class Codes
    {
        public const string NotFound = "VARIABLE_NOT_FOUND";
        public const string NameTaken = "VARIABLE_NAME_TAKEN";
        public const string InUse = "VARIABLE_IN_USE";
    }

    public static AppError NotFound(Guid variableId) =>
        AppError.NotFound(Codes.NotFound, $"Variable '{variableId}' was not found.");

    public static AppError NameTaken(string name, string group) =>
        AppError.Conflict(Codes.NameTaken, $"A variable named '{name}' already exists in group '{group}'.");

    public static AppError InUse(string name, IEnumerable<string> apps) =>
        AppError.Conflict(Codes.InUse, $"Variable '{name}' is used by {string.Join(", ", apps)}. Remove the references first.");
}
