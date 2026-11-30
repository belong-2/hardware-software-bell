using HelpdeskBell.Service;
using Microsoft.Extensions.Options;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options =>
    {
        options.ServiceName =
            "Helpdesk Bell";
    });

builder.Services.AddOptions<HelpdeskBellOptions>().Bind(
        builder.Configuration.GetSection(
            HelpdeskBellOptions.SectionName)).ValidateOnStart();

builder.Services.AddHttpClient<HelpdeskBellBackendClient>((serviceProvider, httpClient) =>
    {
        var options = serviceProvider.GetRequiredService<IOptions<HelpdeskBellOptions>>().Value;

        httpClient.BaseAddress = options.BackendUrl;

        httpClient.Timeout = TimeSpan.FromSeconds(10);
    });

builder.Services.AddHostedService<Worker>();

await builder.Build().RunAsync();
