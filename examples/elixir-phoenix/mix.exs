defmodule RealtimeStackExample.MixProject do
  use Mix.Project

  def project do
    [
      app: :realtimestack_example,
      version: "2026.1225.192913",
      elixir: "~> 1.20.4",
      start_permanent: Mix.env() == :prod,
      deps: deps()
    ]
  end

  def application do
    [mod: {RealtimeStackExample.Application, []}, extra_applications: [:logger, :crypto]]
  end

  defp deps do
    [
      {:phoenix, "1.8.18"},
      {:plug, "1.21.0"},
      {:bandit, "1.14.1"},
      {:redix, "1.9.2"},
      {:req, "0.7.5"},
      {:mint_web_socket, "1.0.6"},
      {:castore, "1.0.22"},
      {:websock_adapter, "0.6.0"},
      {:jason, "1.4.5"}
    ]
  end
end
