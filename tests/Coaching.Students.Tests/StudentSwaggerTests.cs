using Coaching.Students.Api.Controllers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace Coaching.Students.Tests;

public sealed class StudentSwaggerTests
{
    [Fact]
    public async Task Swagger_describes_student_operations_and_optional_details_with_a_binary_photo_upload()
    {
        await using var app = CreateMetadataApplication();

        // Generate metadata without starting API hosting, PostgreSQL, or RabbitMQ.
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");

        Assert.True(document.Paths["/api/students"].Operations.ContainsKey(OperationType.Get));
        Assert.True(document.Paths["/api/students"].Operations.ContainsKey(OperationType.Post));
        var student = document.Paths["/api/students/{id}"];
        Assert.True(student.Operations.ContainsKey(OperationType.Get));
        Assert.True(student.Operations.ContainsKey(OperationType.Put));
        Assert.True(student.Operations.ContainsKey(OperationType.Delete));
        Assert.True(document.Paths["/api/students/{id}/activate"].Operations.ContainsKey(OperationType.Post));

        var photo = document.Paths["/api/students/{id}/photo"];
        Assert.True(photo.Operations.ContainsKey(OperationType.Get));
        var upload = photo.Operations[OperationType.Post].RequestBody.Content["multipart/form-data"].Schema;
        Assert.Equal("string", upload.Properties["photo"].Type);
        Assert.Equal("binary", upload.Properties["photo"].Format);

        foreach (var schemaName in new[] { nameof(CreateStudentRequest), nameof(UpdateStudentRequest) })
        {
            var schema = document.Components.Schemas[schemaName];
            foreach (var field in new[] { "fullNameBangla", "educationSession", "presentAddress", "permanentAddress" })
            {
                Assert.Equal("string", schema.Properties[field].Type);
                Assert.DoesNotContain(field, schema.Required);
            }
        }
    }

    [Fact]
    public async Task Photo_parameter_is_discovered_as_a_form_file()
    {
        await using var app = CreateMetadataApplication();

        var action = app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>()
            .ApiDescriptionGroups.Items.SelectMany(group => group.Items)
            .Single(description => description.HttpMethod == "POST"
                && description.ActionDescriptor is ControllerActionDescriptor controller
                && controller.ControllerTypeInfo.AsType() == typeof(StudentsController)
                && controller.MethodInfo.Name == nameof(StudentsController.UploadPhoto));

        var photo = Assert.Single(action.ParameterDescriptions, parameter => parameter.Name == "photo");
        Assert.Equal(BindingSource.FormFile, photo.Source);
        Assert.Contains(action.SupportedRequestFormats, format => format.MediaType == "multipart/form-data");
    }

    private static WebApplication CreateMetadataApplication()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(StudentsController).Assembly.GetName().Name,
            EnvironmentName = "Development",
        });
        builder.Services.AddControllers().AddApplicationPart(typeof(StudentsController).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options => options.SwaggerDoc("v1", new OpenApiInfo
        {
            Title = "Students API",
            Version = "v1",
        }));
        var app = builder.Build();
        app.MapControllers();
        return app;
    }
}
