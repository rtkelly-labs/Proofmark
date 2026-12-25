# frozen_string_literal: true

Gem::Specification.new do |spec|
  spec.name = "proofmark"
  spec.version = "0.0.0.dev"
  spec.summary = "Runs Proofmark claims against Ruby, alone or as Minitest tests."
  spec.authors = ["Ryan Kelly"]
  spec.homepage = "https://github.com/rtkelly-labs/Proofmark"
  spec.license = "MIT"
  spec.required_ruby_version = ">= 3.2"
  spec.files = Dir["lib/**/*.rb", "exe/*"]
  spec.bindir = "exe"
  spec.executables = ["proofmark-ruby"]
end
