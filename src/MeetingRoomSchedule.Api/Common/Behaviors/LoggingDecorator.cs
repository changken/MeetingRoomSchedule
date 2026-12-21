using MeetingRoomSchedule.Api.Common.Messaging;
using Microsoft.Extensions.Logging;
using Serilog.Context;
using MeetingRoomSchedule.Api.Common;

namespace MeetingRoomSchedule.Api.Common.Behaviors;

internal static class LoggingDecorator
{
    private static void LogFailure(ILogger logger, string kind, string name, Error error)
    {
        LogLevel level = error.Type == ErrorType.Failure ? LogLevel.Error : LogLevel.Warning;

        using (LogContext.PushProperty("Error", error, true))
        {
            // 使用常數樣板避開 CA2254，同時保留既有 structured log 的屬性名稱與文字開頭
            if (kind == "query")
            {
                logger.Log(level, "Completed query {Query} with error", name);
            }
            else
            {
                logger.Log(level, "Completed command {Command} with error", name);
            }
        }
    }

    internal sealed class CommandHandler<TCommand, TResponse>(
        ICommandHandler<TCommand, TResponse> innerHandler,
        ILogger<CommandHandler<TCommand, TResponse>> logger)
        : ICommandHandler<TCommand, TResponse>
        where TCommand : ICommand<TResponse>
    {
        public async Task<Result<TResponse>> Handle(TCommand command, CancellationToken cancellationToken)
        {
            string commandName = typeof(TCommand).Name;

            logger.LogInformation("Processing command {Command}", commandName);

            Result<TResponse> result = await innerHandler.Handle(command, cancellationToken);

            if (result.IsSuccess)
            {
                logger.LogInformation("Completed command {Command}", commandName);
            }
            else
            {
                LogFailure(logger, "command", commandName, result.Error);
            }

            return result;
        }
    }

    internal sealed class CommandBaseHandler<TCommand>(
        ICommandHandler<TCommand> innerHandler,
        ILogger<CommandBaseHandler<TCommand>> logger)
        : ICommandHandler<TCommand>
        where TCommand : ICommand
    {
        public async Task<Result> Handle(TCommand command, CancellationToken cancellationToken)
        {
            string commandName = typeof(TCommand).Name;

            logger.LogInformation("Processing command {Command}", commandName);

            Result result = await innerHandler.Handle(command, cancellationToken);

            if (result.IsSuccess)
            {
                logger.LogInformation("Completed command {Command}", commandName);
            }
            else
            {
                LogFailure(logger, "command", commandName, result.Error);
            }

            return result;
        }
    }

    internal sealed class QueryHandler<TQuery, TResponse>(
        IQueryHandler<TQuery, TResponse> innerHandler,
        ILogger<QueryHandler<TQuery, TResponse>> logger)
        : IQueryHandler<TQuery, TResponse>
        where TQuery : IQuery<TResponse>
    {
        public async Task<Result<TResponse>> Handle(TQuery query, CancellationToken cancellationToken)
        {
            string queryName = typeof(TQuery).Name;

            logger.LogInformation("Processing query {Query}", queryName);

            Result<TResponse> result = await innerHandler.Handle(query, cancellationToken);

            if (result.IsSuccess)
            {
                logger.LogInformation("Completed query {Query}", queryName);
            }
            else
            {
                LogFailure(logger, "query", queryName, result.Error);
            }

            return result;
        }
    }
}
