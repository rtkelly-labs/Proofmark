package proofmark

import (
	"encoding/json"
	"errors"
	"fmt"
	"os"
	"os/exec"
	"regexp"
	"strings"
	"testing"
)

// Result is one claim's result; Code and Message are empty when it holds.
type Result struct {
	File    string `json:"file"`
	Line    int    `json:"line"`
	Column  int    `json:"column"`
	Member  string `json:"member"`
	Claim   string `json:"claim"`
	Outcome string `json:"outcome"`
	Code    string `json:"code"`
	Message string `json:"message"`
}

// Test makes a test of each claim under some paths, over the members of a registry. The test binary is its own backend:
// the engine starts it again, and the copy answers claims here in place of running tests. PROOFMARK names the engine when
// it is not on the path.
func Test(t *testing.T, registry *Registry, paths ...string) {
	t.Helper()
	if os.Getenv(variable) != "" {
		if err := Serve(registry); err != nil {
			fmt.Fprintln(os.Stderr, err)
			os.Exit(1)
		}
		os.Exit(0)
	}
	self, err := os.Executable()
	if err != nil {
		t.Fatal(err)
	}
	var steps []string
	for _, step := range strings.Split(t.Name(), "/") {
		steps = append(steps, "^"+regexp.QuoteMeta(step)+"$")
	}
	results, err := Run(paths, self, "-test.run="+strings.Join(steps, "/"), "-test.count=1", "-test.timeout=0")
	if err != nil {
		t.Fatal(err)
	}
	for _, result := range results {
		t.Run(fmt.Sprintf("%s:%d %s", result.File, result.Line, result.Claim), func(t *testing.T) {
			if result.Outcome != "passed" {
				t.Errorf("%s:%d:%d %s %s", result.File, result.Line, result.Column, result.Code, result.Message)
			}
		})
	}
}

// Run gives the result of every claim under some paths, over any backend's command.
func Run(paths []string, backend ...string) ([]Result, error) {
	engine := os.Getenv("PROOFMARK")
	if engine == "" {
		engine = "proofmark"
	}
	command := exec.Command(engine, append(append(append([]string{"run"}, paths...), "--format", "json", "--"), backend...)...)
	command.Stderr = os.Stderr
	output, err := command.Output()
	var exit *exec.ExitError
	if errors.As(err, &exit) && exit.ExitCode() != 1 {
		return nil, fmt.Errorf("proofmark run failed with exit code %d", exit.ExitCode())
	}
	if err != nil && exit == nil {
		return nil, fmt.Errorf("the proofmark command did not run; put it on the path, or set PROOFMARK to it: %w", err)
	}
	var report struct {
		Claims []Result `json:"claims"`
	}
	if err := json.Unmarshal(output, &report); err != nil {
		return nil, err
	}
	if len(report.Claims) == 0 {
		return nil, fmt.Errorf("%s has no claims", strings.Join(paths, ", "))
	}
	return report.Claims, nil
}
