# AuthStarter — common developer tasks.
# On Windows use Git Bash / WSL, or run the underlying `dotnet`/`docker` commands directly.

SOLUTION := AuthStarter.slnx
API := src/AuthStarter.Api
INFRA := src/AuthStarter.Infrastructure

.DEFAULT_GOAL := help

.PHONY: help
help: ## Show this help
	@grep -E '^[a-zA-Z_-]+:.*?## .*$$' $(MAKEFILE_LIST) | sort | awk 'BEGIN {FS = ":.*?## "}; {printf "  \033[36m%-18s\033[0m %s\n", $$1, $$2}'

.PHONY: restore
restore: ## Restore NuGet packages
	dotnet restore $(SOLUTION)

.PHONY: build
build: ## Build the whole solution
	dotnet build $(SOLUTION) -c Release --no-restore

.PHONY: format
format: ## Apply code style (dotnet format)
	dotnet format $(SOLUTION)

.PHONY: format-check
format-check: ## Verify code style without changing files
	dotnet format $(SOLUTION) --verify-no-changes

.PHONY: test
test: ## Run all tests
	dotnet test $(SOLUTION) -c Release

.PHONY: test-unit
test-unit: ## Run only fast unit tests
	dotnet test tests/AuthStarter.Domain.UnitTests -c Release
	dotnet test tests/AuthStarter.Application.UnitTests -c Release

.PHONY: coverage
coverage: ## Collect coverage across all test projects, merge a report, and enforce the ratchet gate (needs Docker)
	bash scripts/coverage.sh

.PHONY: up
up: ## Start the full stack (API + Postgres + pgAdmin)
	docker compose up --build -d

.PHONY: down
down: ## Stop the stack
	docker compose down

.PHONY: logs
logs: ## Tail API logs
	docker compose logs -f api

.PHONY: migration
migration: ## Add an EF Core migration: make migration name=AddFoo
	dotnet ef migrations add $(name) --project $(INFRA) --startup-project $(API) --output-dir Persistence/Migrations

.PHONY: migrate
migrate: ## Apply EF Core migrations to the dev database
	dotnet ef database update --project $(INFRA) --startup-project $(API)

.PHONY: bundle
bundle: ## Produce a self-contained migration bundle for gated prod deploys
	dotnet ef migrations bundle --project $(INFRA) --startup-project $(API) --output artifacts/migrate --force
