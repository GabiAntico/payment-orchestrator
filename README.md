# Payment Orchestrator

A small payment orchestrator built with .NET 11, ASP.NET Core, EF Core and Blazor.

Merchants integrate one API. Each payment is routed among several (simulated) payment processors by cost and availability, fails over without ever charging twice, notifies the merchant through signed webhooks, and is reconciled against each processor's settlement file.

> **Status:** work in progress. See [`docs/PRODUCT.md`](docs/PRODUCT.md) for the business rules and [`docs/DECISIONS.md`](docs/DECISIONS.md) for the design decisions.

## License

[MIT](LICENSE)
