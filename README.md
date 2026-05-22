# Dapr Workshop Solutions

![Dapr sidecar](imgs/dapr_sidecar_pixelart.png)

This repository contains the solutions to the challenges for the [Dapr Workshop](https://github.com/diagrid-labs/dapr-workshop) created by [Diagrid](https://www.diagrid.io/). It is the solutions counterpart to the starting-point repos ([dapr-workshop-csharp](https://github.com/diagrid-labs/dapr-workshop-csharp) and [dapr-workshop-python](https://github.com/diagrid-labs/dapr-workshop-python)) — use it to check your answers, unblock yourself on a challenge, or read through a working reference implementation.

## Prerequisites

For the .NET solutions:

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

For the Python solutions:

- Python 3.11+

For both:

- [Docker Desktop](https://www.docker.com/products/docker-desktop/)
- [Dapr CLI](https://docs.dapr.io/getting-started/install-dapr-cli/) (initialized via `dapr init`)
- A REST client such as [cURL](https://curl.se/) or the VSCode [REST Client extension](https://marketplace.visualstudio.com/items?itemName=humao.rest-client)

## Running a solution locally

Each solution folder contains a Dapr multi-app run file. To run a solution end-to-end, change into the solution directory and use the Dapr CLI, for example:

```bash
cd solutions/dotnet
dapr run -f .
```

```bash
cd solutions/python
dapr run -f .
```

Use the `Endpoints.http` file in each solution folder with the VSCode REST Client (or the equivalent `curl` requests) to drive the services.

## Project structure

- `solutions/dotnet/` — Completed .NET solutions: `PizzaStorefront`, `PizzaOrder`, `PizzaKitchen`, `PizzaDelivery`, `PizzaWorkflow`, plus the `DaprWorkshop.sln`, `dapr.yaml`, `Endpoints.http`, and shared `resources/`.
- `solutions/python/` — Completed Python solutions: `pizza-storefront`, `pizza-order`, `pizza-kitchen`, `pizza-delivery`, `pizza-workflow`, plus `dapr.yaml`, `Endpoints.http`, and shared `resources/`.
- `imgs/` — Images referenced by this README.

---

Join the [Dapr Discord](https://diagrid.ws/dapr-discord) for Q&A and chat with other community members!
