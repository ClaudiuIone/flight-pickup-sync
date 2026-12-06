# CrewPickup page

This folder is the browser page for the service. It is extra. The take-home brief doesn't ask for a screen.

The page is an Angular app. The build writes into src/CrewPickup.Api/wwwroot, and the API serves that folder at /.

From this folder:

npm install
npm run build

Then run the API and open http://localhost:8080. The examples on the page call the live service and write to the database.
