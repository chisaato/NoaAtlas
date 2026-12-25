package main

import (
	"errors"
	"fmt"
	"os"

	"noa-atlas/cli/internal/cli"
)

type exitCoder interface {
	ExitCode() int
}

func main() {
	cmd := cli.NewRootCmd()
	cmd.SilenceErrors = true
	if err := cmd.Execute(); err != nil {
		fmt.Fprintln(os.Stderr, err)
		var ec exitCoder
		if errors.As(err, &ec) {
			os.Exit(ec.ExitCode())
		}
		os.Exit(1)
	}
}
