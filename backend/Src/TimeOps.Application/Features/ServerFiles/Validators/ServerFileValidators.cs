using FluentValidation;
using TimeOps.Contracts.ServerFiles;

namespace TimeOps.Application.Features.ServerFiles.Validators;

internal static class ServerFileRules
{
    private const string PathMessage = "Enter an absolute path (starting with /) of at most 4096 characters.";
    private const string NameMessage = "Enter a name without '/', of at most 255 bytes; '.' and '..' are not names.";

    public static IRuleBuilderOptions<T, string> ServerPath<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(ServerFilePaths.IsValid).WithMessage(PathMessage);

    public static IRuleBuilderOptions<T, string> ServerFileName<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(ServerFilePaths.IsValidName).WithMessage(NameMessage);
}

/// <summary>A path on its own (list, download); <see cref="Path"/> names the field in the error.</summary>
public sealed record ServerFilePathQuery(string Path);

public sealed class ServerFilePathQueryValidator : AbstractValidator<ServerFilePathQuery>
{
    public ServerFilePathQueryValidator() => RuleFor(x => x.Path).ServerPath();
}

public sealed class CreateServerDirectoryRequestValidator : AbstractValidator<CreateServerDirectoryRequest>
{
    private const string NewFolderMessage = "Enter the new folder's path; its name has at most 255 bytes.";

    public CreateServerDirectoryRequestValidator()
    {
        RuleFor(x => x.Path).Cascade(CascadeMode.Stop).ServerPath()
            .Must(path => ServerFilePaths.IsValidName(ServerFilePaths.NameOf(ServerFilePaths.Normalize(path)))).WithMessage(NewFolderMessage);
    }
}

public sealed class RenameServerFileRequestValidator : AbstractValidator<RenameServerFileRequest>
{
    public RenameServerFileRequestValidator()
    {
        RuleFor(x => x.Path).ServerPath();
        RuleFor(x => x.NewName).ServerFileName();
    }
}

public sealed class DeleteServerFileRequestValidator : AbstractValidator<DeleteServerFileRequest>
{
    public DeleteServerFileRequestValidator() => RuleFor(x => x.Path).ServerPath();
}

public sealed class UploadServerFileRequestValidator : AbstractValidator<UploadServerFileRequest>
{
    public UploadServerFileRequestValidator()
    {
        RuleFor(x => x.Directory).ServerPath();
        RuleFor(x => x.Name).ServerFileName();
    }
}
