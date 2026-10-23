using FluentValidation;
using FluentValidation.Results;
using MeetingRoomSchedule.Products;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace MeetingRoomSchedule.Controllers;

[ApiController]
[Route("[controller]")]
public class HomeController : ControllerBase
{
    public record Request(string Title, string Text);
    public record Response(Guid Id, string Title, string Text);
    
    public sealed class Validator : AbstractValidator<Request>
    {
        public Validator()
        {
            RuleFor(x => x.Title)
                .NotEmpty()
                .WithMessage("Title is required.");
            RuleFor(x => x.Text)
                .NotEmpty()
                .WithMessage("Text is required.");
        }
    }    
    [HttpGet]
    public async Task<Results<Ok<Response>, BadRequest<List<ValidationFailure>>>> Index(
        Request request,
        IValidator<Request> validator)
    {
        return TypedResults.Ok(
            new Response(
            Id : Guid.NewGuid(),
            Title : request.Title,
            Text : request.Text
        ));
    }
}