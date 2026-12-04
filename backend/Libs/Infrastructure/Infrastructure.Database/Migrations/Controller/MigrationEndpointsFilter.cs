using Infrastructure.Database.Options;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace Infrastructure.Database.Migrations.Controller;

/// <summary>
/// Отдаёт 404 на служебные маршруты миграций, пока они не включены опцией
/// <see cref="PostgresOptions.MigrationEndpointsEnabled"/>
/// </summary>
internal sealed class MigrationEndpointsFilter : IActionFilter
{
    private readonly IOptions<PostgresOptions> _options;

    public MigrationEndpointsFilter(IOptions<PostgresOptions> options)
    {
        _options = options;
    }

    /// <inheritdoc />
    public void OnActionExecuting(ActionExecutingContext context)
    {
        if (!_options.Value.MigrationEndpointsEnabled)
        {
            context.Result = new StatusCodeResult(StatusCodes.Status404NotFound);
        }
    }

    /// <inheritdoc />
    public void OnActionExecuted(ActionExecutedContext context)
    {
    }
}
