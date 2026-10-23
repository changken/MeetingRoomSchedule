using FluentValidation;
using FluentValidation.Results;
using MeetingRoomSchedule.Endpoints;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MeetingRoomSchedule.Products
{
    public static class CreateProduct
    {
        //請求回應dto
        public record Request(string name, decimal price);
        public record Response(Guid id, string name, decimal price);

        //驗證器
        public sealed class Validator : AbstractValidator<Request>
        {
            public Validator()
            {
                RuleFor(x => x.name).NotEmpty().WithMessage("Name is required.");
                RuleFor(x => x.price).GreaterThan(0).WithMessage("Price must be a positive number.");
            }
        }

        //api端點
        public sealed class Endpoint : IEndpoint
        {
            public void MapEndpoint(IEndpointRouteBuilder app)
            {
                app.MapPost("/products", Handler).WithTags("Products");
            }
        }

        //實際的處理器
        public static async Task<Results<Ok<Response>, BadRequest<List<ValidationFailure>>>> Handler(Request request, AppDbContext db, IValidator<Request> validator)
        {
            //如果請求不通過
            var validatedResult = validator.Validate(request);
            if (!validatedResult.IsValid)
            {
                return TypedResults.BadRequest(
                    validatedResult.Errors);
            }

            //到dbcontext中存檔
            var product = new Product { Name = request.name, Price = request.price };
        
            var res = await db.Products.AddAsync(product);
            await db.SaveChangesAsync();

            //回傳
            return TypedResults.Ok(new Response(res.Entity.Id, res.Entity.Name, res.Entity.Price));
        }
    }
}
