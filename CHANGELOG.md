# Changelog

## [1.3.0](https://github.com/GabiAntico/payment-orchestrator/compare/v1.2.0...v1.3.0) (2026-12-24)


### Features

* **payments:** add an optional merchant reference ([#64](https://github.com/GabiAntico/payment-orchestrator/issues/64)) ([d1715de](https://github.com/GabiAntico/payment-orchestrator/commit/d1715deea573963eb3fbe49ba13a86d960ab9a49))

## [1.2.0](https://github.com/GabiAntico/payment-orchestrator/compare/v1.1.0...v1.2.0) (2026-12-22)


### Features

* **api:** merchant overview with payments by status, approval rate and money by currency ([#55](https://github.com/GabiAntico/payment-orchestrator/issues/55)) ([4e5dd40](https://github.com/GabiAntico/payment-orchestrator/commit/4e5dd40194e8704a25681d70acb8f84d49a7d16c))
* **panel:** bar charts for approval, failure and time to answer in the metrics page ([#57](https://github.com/GabiAntico/payment-orchestrator/issues/57)) ([8b71d44](https://github.com/GabiAntico/payment-orchestrator/commit/8b71d44a970ad045ce23126617717ff22d5410fc))
* **panel:** codes in words, the payments list leads with amount and status ([#58](https://github.com/GabiAntico/payment-orchestrator/issues/58)) ([091eaa5](https://github.com/GabiAntico/payment-orchestrator/commit/091eaa5676cd8257c13cf248917555af853d8c80))
* **panel:** overview home page with stat tiles and what needs attention ([#56](https://github.com/GabiAntico/payment-orchestrator/issues/56)) ([62ccfac](https://github.com/GabiAntico/payment-orchestrator/commit/62ccfacd100c111e8d6dd00a8941e3691894d38e))
* **panel:** visual system with sidebar, light and dark themes and badges ([#54](https://github.com/GabiAntico/payment-orchestrator/issues/54)) ([40fc734](https://github.com/GabiAntico/payment-orchestrator/commit/40fc7345247e8b4b1f97e75b2cd1d727cbd46144))
* **panel:** webhooks page to set the endpoint, see deliveries and send them again ([#59](https://github.com/GabiAntico/payment-orchestrator/issues/59)) ([3294a1b](https://github.com/GabiAntico/payment-orchestrator/commit/3294a1b25b7dbaeba86b6dd4496fb66674293da8))


### Bug Fixes

* **deploy:** count the client behind Render's three proxies ([#53](https://github.com/GabiAntico/payment-orchestrator/issues/53)) ([26cc766](https://github.com/GabiAntico/payment-orchestrator/commit/26cc766c9f9268e2da86e04989cc8206a190e6fe)), closes [#1](https://github.com/GabiAntico/payment-orchestrator/issues/1)

## [1.1.0](https://github.com/GabiAntico/payment-orchestrator/compare/v1.0.0...v1.1.0) (2026-12-20)


### Features

* **api:** diagnose the proxy chain behind the hosting platform without logging addresses ([#49](https://github.com/GabiAntico/payment-orchestrator/issues/49)) ([73e2b0c](https://github.com/GabiAntico/payment-orchestrator/commit/73e2b0cc509dbce9ec1504c599b179ad33fb4f21))

## [1.0.0](https://github.com/GabiAntico/payment-orchestrator/compare/v0.1.0...v1.0.0) (2026-12-20)


### Features

* **deploy:** count each client behind Render's two proxies, and link the live demo ([#45](https://github.com/GabiAntico/payment-orchestrator/issues/45)) ([85a5733](https://github.com/GabiAntico/payment-orchestrator/commit/85a573314f26e07a913bd8d1e8c9faca1980cb35))

## 0.1.0 (2026-12-20)


### Features

* **accounts:** let people sign up and sign in to the panel with an email and a password ([#28](https://github.com/GabiAntico/payment-orchestrator/issues/28)) ([40c9771](https://github.com/GabiAntico/payment-orchestrator/commit/40c9771e3339d5f988c8ffc513e699062e5a9931))
* **api:** add clean architecture solution skeleton ([#2](https://github.com/GabiAntico/payment-orchestrator/issues/2)) ([9016891](https://github.com/GabiAntico/payment-orchestrator/commit/9016891b1dcf2d035bbe1f041348ae53257d0129))
* **api:** rate limit the API per merchant and per client address ([#7](https://github.com/GabiAntico/payment-orchestrator/issues/7)) ([28d30a0](https://github.com/GabiAntico/payment-orchestrator/commit/28d30a0bd62a49b13e187edfc076efada94366c5))
* **api:** run the API and SQL Server locally with Docker Compose ([#4](https://github.com/GabiAntico/payment-orchestrator/issues/4)) ([cb0293d](https://github.com/GabiAntico/payment-orchestrator/commit/cb0293d1d8a90bba6662ef6bebd78f167e05611d))
* **db:** add persistence foundation with EF Core and Testcontainers ([#3](https://github.com/GabiAntico/payment-orchestrator/issues/3)) ([f1aab73](https://github.com/GabiAntico/payment-orchestrator/commit/f1aab738a20fbd7eb3d8ce392a811450ffa9d0d9))
* **deploy:** render blueprint for the public demo on Render and Neon ([#37](https://github.com/GabiAntico/payment-orchestrator/issues/37)) ([39554b0](https://github.com/GabiAntico/payment-orchestrator/commit/39554b09abce167a02eb3bebd2d376de3c2c5dd6))
* **deploy:** trust the hosting proxy's forwarded headers and keep the panel's session keys ([#35](https://github.com/GabiAntico/payment-orchestrator/issues/35)) ([b709b32](https://github.com/GabiAntico/payment-orchestrator/commit/b709b323788921365c0588b1a6bcc57ec8ec647d))
* **domain:** add Money and the payment state machine ([#8](https://github.com/GabiAntico/payment-orchestrator/issues/8)) ([efb4186](https://github.com/GabiAntico/payment-orchestrator/commit/efb418684a45c173ab30f531dff0919291ef6168))
* **merchants:** register merchants and authenticate them with API keys ([#5](https://github.com/GabiAntico/payment-orchestrator/issues/5)) ([2bfd171](https://github.com/GabiAntico/payment-orchestrator/commit/2bfd17132f047a68bd4675d0097419a3749bc64a))
* **metrics:** report each processor's outcomes, rates and latency, and show them in the panel ([#33](https://github.com/GabiAntico/payment-orchestrator/issues/33)) ([5ee5c78](https://github.com/GabiAntico/payment-orchestrator/commit/5ee5c78b8764074a731e65d5a1e9cd6306cbacd6))
* **panel:** add the Blazor merchant panel with sign-up, sign-in and the payments list ([#30](https://github.com/GabiAntico/payment-orchestrator/issues/30)) ([6582123](https://github.com/GabiAntico/payment-orchestrator/commit/6582123c054f5befd36d7fe842224ad62df6351e))
* **panel:** edit routing rules in the panel, saved only from the revision they were read at ([#32](https://github.com/GabiAntico/payment-orchestrator/issues/32)) ([7677fa9](https://github.com/GabiAntico/payment-orchestrator/commit/7677fa9da4e87f8ab1386825688f2ce59d09f867))
* **panel:** show a payment's detail and refund it from the panel ([#31](https://github.com/GabiAntico/payment-orchestrator/issues/31)) ([aaa24a2](https://github.com/GabiAntico/payment-orchestrator/commit/aaa24a21caad609e632ee7a613268780f504a6fd))
* **panel:** show what reconciliation found about the merchant's payments ([#34](https://github.com/GabiAntico/payment-orchestrator/issues/34)) ([2884989](https://github.com/GabiAntico/payment-orchestrator/commit/288498944b7dbac553d281045f2c7e632ec2a6a0))
* **payments:** capture and void payments ([#10](https://github.com/GabiAntico/payment-orchestrator/issues/10)) ([633eb33](https://github.com/GabiAntico/payment-orchestrator/commit/633eb33abcdeeeb4a78af185b8dc038a3ef02f3a))
* **payments:** circuit breaker per processor ([#16](https://github.com/GabiAntico/payment-orchestrator/issues/16)) ([ce2e148](https://github.com/GabiAntico/payment-orchestrator/commit/ce2e148fa9f142de5cccf9a457690af0b70d0bc4))
* **payments:** create payments with idempotency keys ([#9](https://github.com/GabiAntico/payment-orchestrator/issues/9)) ([7db12b1](https://github.com/GabiAntico/payment-orchestrator/commit/7db12b16a3a43cd085d2c09745d2a45b074022cc))
* **payments:** expire uncaptured authorizations ([#12](https://github.com/GabiAntico/payment-orchestrator/issues/12)) ([68c182a](https://github.com/GabiAntico/payment-orchestrator/commit/68c182a58c189a502f9693e11051f8b28d59005a))
* **payments:** fail over across processors with recorded attempts ([#15](https://github.com/GabiAntico/payment-orchestrator/issues/15)) ([1ebdf2d](https://github.com/GabiAntico/payment-orchestrator/commit/1ebdf2dbebe103bdb1072c8cf4b5db3d46098f9c))
* **payments:** let each merchant list its own payments, newest first ([#29](https://github.com/GabiAntico/payment-orchestrator/issues/29)) ([f44d2f0](https://github.com/GabiAntico/payment-orchestrator/commit/f44d2f0f22a9131aba85077cbf72e14247a8fa82))
* **payments:** record payment status changes as events in a transactional outbox ([#18](https://github.com/GabiAntico/payment-orchestrator/issues/18)) ([9433162](https://github.com/GabiAntico/payment-orchestrator/commit/94331622045d417ede9cb7367f4967f8412fefab))
* **payments:** refund captured payments ([#11](https://github.com/GabiAntico/payment-orchestrator/issues/11)) ([b82ab2d](https://github.com/GabiAntico/payment-orchestrator/commit/b82ab2d60a5f4945ada982652557d21278dbb610))
* **payments:** resolve Unknown payments with a processor status query ([#17](https://github.com/GabiAntico/payment-orchestrator/issues/17)) ([f5fc7b1](https://github.com/GabiAntico/payment-orchestrator/commit/f5fc7b14d5c1a327cc77fb71779e73c3c5aca7f7))
* **payments:** route payments across several processors ([#13](https://github.com/GabiAntico/payment-orchestrator/issues/13)) ([147ed3b](https://github.com/GabiAntico/payment-orchestrator/commit/147ed3b9b60ba526e46eea011b7ecc3f64dd03c6))
* **processors:** keep durable records of what each simulated processor did ([#23](https://github.com/GabiAntico/payment-orchestrator/issues/23)) ([a337f52](https://github.com/GabiAntico/payment-orchestrator/commit/a337f52ab395660bcb196c258518824a17c829c9))
* **reconciliation:** let each merchant list and read its own discrepancies ([#27](https://github.com/GabiAntico/payment-orchestrator/issues/27)) ([3f56261](https://github.com/GabiAntico/payment-orchestrator/commit/3f562617f068844028e289265563a90c51913d84))
* **reconciliation:** publish each simulated processor's daily settlement file ([#24](https://github.com/GabiAntico/payment-orchestrator/issues/24)) ([1cd282c](https://github.com/GabiAntico/payment-orchestrator/commit/1cd282cabad7a8d4ea4fc510c5a4231016d8a3f0))
* **reconciliation:** reconcile each processor's settlement files with our records ([#25](https://github.com/GabiAntico/payment-orchestrator/issues/25)) ([39ad7d8](https://github.com/GabiAntico/payment-orchestrator/commit/39ad7d8fcbeb2791dfec8f6e21012f3f1da7d04d))
* **reconciliation:** report status mismatches and inject settlement mistakes with test tokens ([#26](https://github.com/GabiAntico/payment-orchestrator/issues/26)) ([b21ba30](https://github.com/GabiAntico/payment-orchestrator/commit/b21ba30ac7671f5b236c86fd0264994d965409ca))
* **routing:** per-merchant routing rules ([#14](https://github.com/GabiAntico/payment-orchestrator/issues/14)) ([c52dc12](https://github.com/GabiAntico/payment-orchestrator/commit/c52dc125d7ffa311033a1422de9fdbf197a9e05a))
* **webhooks:** deliver payment events to merchants, signed and retried ([#21](https://github.com/GabiAntico/payment-orchestrator/issues/21)) ([a03bc32](https://github.com/GabiAntico/payment-orchestrator/commit/a03bc32e9fe5f054415568daa5c4dabb0ac84afc))
* **webhooks:** let merchants set a webhook endpoint with a signing secret ([#19](https://github.com/GabiAntico/payment-orchestrator/issues/19)) ([0b56d3f](https://github.com/GabiAntico/payment-orchestrator/commit/0b56d3feadbbc472ec8ab8b509ad7b37cd46f6e7))
* **webhooks:** show webhook delivery status and redeliver events on request ([#22](https://github.com/GabiAntico/payment-orchestrator/issues/22)) ([6936656](https://github.com/GabiAntico/payment-orchestrator/commit/69366562f3ca3b604c67dd3d8937d9e73262ceb5))


### Bug Fixes

* **api:** log the correlation id scope as readable text ([#6](https://github.com/GabiAntico/payment-orchestrator/issues/6)) ([6f08452](https://github.com/GabiAntico/payment-orchestrator/commit/6f084522313944adb90c22430c7bbdb0ea91bda6))
