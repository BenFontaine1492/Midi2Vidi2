# Start the GUI in the browser:
#   make startup
# The GUI is a Vue app in gui-src/; `make startup` builds it into gui/dist/ first.

.PHONY: help startup build gui gui-install gui-dev clean-cache clean

help:
	@echo Targets:
	@echo   make startup      build the GUI and start the app in the browser
	@echo   make build        compile the C# project
	@echo   make gui          build the GUI only (installs its packages the first time)
	@echo   make gui-dev      GUI dev server with live reload (run make startup in a second terminal)
	@echo   make clean-cache  delete the rendered clip cache
	@echo   make clean        delete build output and cache

startup: gui
	dotnet run

build:
	dotnet build

gui-src/node_modules: gui-src/package.json
	cd gui-src && npm install

gui-install: gui-src/node_modules

gui: gui-src/node_modules
	cd gui-src && npm run build

gui-dev: gui-src/node_modules
	cd gui-src && npm run dev

clean-cache:
	powershell -NoProfile -Command "Remove-Item -Recurse -Force .cache -ErrorAction SilentlyContinue; exit 0"

clean: clean-cache
	dotnet clean
