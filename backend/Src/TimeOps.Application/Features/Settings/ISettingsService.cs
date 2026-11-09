using TimeOps.Contracts.Servers;

namespace TimeOps.Application.Features.Settings;

public interface ISettingsService
{
    UiSettingsResponse GetUiSettings();
}
