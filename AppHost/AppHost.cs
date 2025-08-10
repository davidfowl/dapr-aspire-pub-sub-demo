using System.Reflection;
using AppHost;
using Aspire.Hosting.Lifecycle;
using CommunityToolkit.Aspire.Hosting.Dapr;
using Microsoft.Extensions.DependencyInjection;
using Projects;

var executingPath = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)
    ?? throw new("Where am I?");

var builder = DistributedApplication.CreateBuilder(args);

builder.AddDapr();

builder.Services.AddLifecycleHook<FlowDaprSidecarAnnotations>();

var mqtt = builder
    .AddContainer("mqtt", "eclipse-mosquitto")
    .WithBindMount(Path.Join("resources", "mosquitto", "config"), "/mosquitto/config")
    .WithVolume("dapr-aspire-demo-mqtt", "/mosquitto/data")
    .WithEndpoint(1883, 1883);

var amqpUsername = builder.AddParameter("amqp-username", "demo");
var amqpPassword = builder.AddParameter("amqp-password", "demo");
var amqp = builder
    .AddRabbitMQ("amqp", amqpUsername, amqpPassword, port: 5672)
    .WithDataVolume("dapr-aspire-demo-amqp")
    .WithManagementPlugin()
;

// dapr publish --publish-app-id event-receiver --pubsub mqtt-pubsub --topic demo --data 'ok'
var data = "hello world";
var pubsub = "mqtt-pubsub";
var topic = "demo";

builder.AddExecutable("event-publisher", "dapr", builder.AppHostDirectory)
       .WithExplicitStart()
       .WithArgs(context =>
       {
           context.Args.Add("publish");
           context.Args.Add("--publish-app-id");
           context.Args.Add("event-receiver");
           context.Args.Add("--pubsub");
           context.Args.Add(pubsub);
           context.Args.Add("--topic");
           context.Args.Add(topic);
           context.Args.Add("--data");
           context.Args.Add(data);
       })
       .WithCommand("send-message", "Publish Message", async context =>
       {
#pragma warning disable ASPIREINTERACTION001 // Type is for evaluation purposes only and is subject to change or removal in future updates. Suppress this diagnostic to proceed.
           var interactionService = context.ServiceProvider.GetRequiredService<IInteractionService>();
           var rcs = context.ServiceProvider.GetRequiredService<ResourceCommandService>();

           var inputs = new InteractionInput[]
           {
               new()
               {
                 Label = "Topic",
                  InputType = InputType.Text,
                  Value = topic
               },
               new()
               {
                   Label = "Data",
                   InputType = InputType.Text,
                   Value = data
               }
           };

           var result = await interactionService.PromptInputsAsync("Publish Message",
                "Enter data to send a message",
                inputs,
                cancellationToken: context.CancellationToken);

           if (result.Canceled)
           {
               return CommandResults.Success();
           }

           topic = result.Data[0].Value;
           data = result.Data[1].Value;

           return await rcs.ExecuteCommandAsync(context.ResourceName, "resource-start");
       },
       new()
       {
           IconName = "Send",
           IconVariant = IconVariant.Regular,
           IsHighlighted = true
       });


var eventReceiver = builder
    .AddProject<EventReceiver>("event-receiver")
    // see: https://docs.dapr.io/reference/cli/dapr-run/
    .WithDaprSidecar(new DaprSidecarOptions
    {
        LogLevel = "debug",
        ResourcesPaths = [ Path.Join(executingPath, "resources", "dapr") ]
    })
    .WaitFor(mqtt)
    .WaitFor(amqp)
;

builder.Build().Run();
